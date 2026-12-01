using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;
using Dexc.Autopilot.Compiler;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The control side of Dexc Aging, one for a build of a workspace.
	///
	///   run --build name [--port 7893]     keep the build playing its mission, and serve the page
	///   compile --build name               compile the adopted definitions and say what is wrong
	///   skills                             check the skills against the library and the build
	///   init                               write Aging/aging.json with the defaults
	///   light wait [--timeout 90]          take the next question for the light agent, as one line of JSON; exits with 3 when none came
	///   light answer id json               answer it, as the light agent
	///
	/// It is found from DEXC_WORKSPACE or from the folder it is started in, as ws is.
	/// </summary>
	internal static class Program
	{
		private const int DefaultPort = 7893;

		private static async Task<int> Main(string[] arguments)
		{
			Console.OutputEncoding = new UTF8Encoding(false);
			try
			{
				var workspace = Workspace.Find();
				var folders = new AgingFolders(workspace.Directory);
				var settings = folders.LoadSettings();
				switch (arguments.Length > 0 ? arguments[0] : string.Empty)
				{
					case "init":
						folders.SaveSettings(settings);
						Directory.CreateDirectory(folders.Common);
						Console.WriteLine(folders.SettingsFile);
						return 0;
					case "compile":
						return Compile(workspace, folders, Build(workspace, arguments));
					case "skills":
						var failures = AgingSkills.Check(folders, new WorkspacePlayer(workspace, Build(workspace, arguments)).ResponseFile);
						foreach (var failure in failures)
							Console.WriteLine(failure);
						Console.WriteLine(failures.Count == 0 ? "The skills pass." : failures.Count + " problems.");
						return failures.Count == 0 ? 0 : 1;
					case "run":
						return await Run(workspace, folders, settings, arguments);
					case "light":
						return await Light(folders, Build(workspace, arguments), arguments);
					default:
						Console.Error.WriteLine("usage: run --build name [--port n] | compile --build name | skills | init | light wait [--timeout 90] | light answer id json");
						return 2;
				}
			}
			catch (InvalidOperationException exception)
			{
				Console.Error.WriteLine(exception.Message);
				return 1;
			}
		}

		private static string Build(Workspace workspace, string[] arguments)
		{
			var name = Option(arguments, "build", workspace.File.Builds.Count == 1 ? workspace.File.Builds.Keys.First() : null);
			if (name == null || !workspace.File.Builds.ContainsKey(name))
				throw new InvalidOperationException("Name the build with --build. The workspace has: " + string.Join(", ", workspace.File.Builds.Keys));
			return name;
		}

		private static int Compile(Workspace workspace, AgingFolders folders, string name)
		{
			var sources = folders.Adopted(name);
			if (sources.Count == 0)
			{
				Console.WriteLine("No definitions are adopted yet.");
				return 0;
			}

			var build = AgingCompiler.Build(sources, new WorkspacePlayer(workspace, name).ResponseFile);
			foreach (var error in build.Errors)
				Console.WriteLine(error);
			Console.WriteLine(build.Ok ? build.Units.Count + " definitions compile." : build.Errors.Count + " errors.");
			return build.Ok ? 0 : 1;
		}

		private static async Task<int> Run(Workspace workspace, AgingFolders folders, AgingSettings settings, string[] arguments)
		{
			var name = Build(workspace, arguments);
			var port = int.Parse(Option(arguments, "port", DefaultPort.ToString(CultureInfo.InvariantCulture)), CultureInfo.InvariantCulture);
			var store = new AgingStore(folders.Store);
			var game = new AgingWorkspaceGame(workspace, name, folders, settings);
			var waiting = settings.Light.Mode == AgingLightSettings.Wait ? new AgingWaitingLight(folders.LightShots(name)) : null;
			var light = waiting ?? (settings.Light.Mode == AgingLightSettings.Api ? new AgingLightAgent(settings.Light) : (IAgingLightAgent)null);
			var control = new AgingControl(folders, settings, game, store, light, new AgingProcessLauncher(), () => DateTime.UtcNow);
			await using var server = new AgingServer(control, waiting, port, Path.Combine(AppContext.BaseDirectory, "wwwroot"), folders.Record(name));
			await server.Start();
			control.Url = server.Url;
			if (waiting != null)
			{
				// Where "light wait" finds this control side. It holds the light agent's credential and no other.
				Directory.CreateDirectory(folders.Store);
				File.WriteAllText(folders.LightDoor(name), new JsonObject { ["url"] = server.Url, ["token"] = control.LightToken }.ToJsonString());
			}

			Console.WriteLine("Dexc Aging of " + name + " in " + workspace.Directory);
			Console.WriteLine(server.Url + "?token=" + control.HumanToken);
			using var stop = new CancellationTokenSource();
			Console.CancelKeyPress += (_, press) =>
			{
				press.Cancel = true;
				stop.Cancel();
			};
			string halted = null;
			while (!stop.IsCancellationRequested)
			{
				control.Tick();
				if (control.Halted != halted)
				{
					halted = control.Halted;
					Console.WriteLine(halted == null ? "Going on." : "Stopped: " + halted);
				}

				try
				{
					await Task.Delay(TimeSpan.FromSeconds(settings.PollSeconds), stop.Token);
				}
				catch (TaskCanceledException)
				{
					break;
				}
			}

			return 0;
		}

		/// <summary>Exit code of light wait when nothing came in time. The same as ws agent wait.</summary>
		private const int NothingCame = 3;

		/// <summary>The light agent's side: a session that waits runs wait, answers with answer, and runs wait again.</summary>
		private static async Task<int> Light(AgingFolders folders, string name, string[] arguments)
		{
			var door = folders.LightDoor(name);
			if (!File.Exists(door))
				throw new InvalidOperationException("No control side of " + name + " waits for a light agent. Start it with run, with light.mode \"wait\".");
			var endpoint = JsonNode.Parse(File.ReadAllText(door));
			var seconds = double.Parse(Option(arguments, "timeout", "90"), CultureInfo.InvariantCulture);
			using var client = new HttpClient { BaseAddress = new Uri((string)endpoint["url"]), Timeout = TimeSpan.FromSeconds(seconds + 30) };
			client.DefaultRequestHeaders.Add(AgingServer.TokenHeader, (string)endpoint["token"]);
			try
			{
				switch (arguments.Length > 1 ? arguments[1] : string.Empty)
				{
					case "wait":
						var next = await client.PostAsync("api/aging/light/next?timeout=" + seconds.ToString(CultureInfo.InvariantCulture), null);
						if (next.StatusCode == HttpStatusCode.NoContent)
						{
							Console.Error.WriteLine("Nothing for the light agent in " + seconds + " seconds.");
							return NothingCame;
						}

						Console.WriteLine(await next.Content.ReadAsStringAsync());
						return next.IsSuccessStatusCode ? 0 : 1;
					case "answer":
						if (arguments.Length < 4 || !(JsonNode.Parse(arguments[3]) is JsonObject answer))
							throw new InvalidOperationException("light answer <id> <json object>");
						var body = new JsonObject { ["id"] = arguments[2], ["answer"] = answer }.ToJsonString();
						var answered = await client.PostAsync("api/aging/light/answer", new StringContent(body, Encoding.UTF8, "application/json"));
						var text = await answered.Content.ReadAsStringAsync();
						Console.WriteLine(text);
						return answered.IsSuccessStatusCode && (bool?)JsonNode.Parse(text)?["ok"] == true ? 0 : 1;
					default:
						throw new InvalidOperationException("light wait [--timeout 90] | light answer <id> <json object>");
				}
			}
			catch (Exception exception) when (exception is HttpRequestException || exception is System.Text.Json.JsonException)
			{
				throw new InvalidOperationException("The control side did not take it: " + exception.Message);
			}
		}

		private static string Option(string[] arguments, string name, string fallback)
		{
			var index = Array.IndexOf(arguments, "--" + name);
			return index >= 0 && index + 1 < arguments.Length ? arguments[index + 1] : fallback;
		}
	}
}
