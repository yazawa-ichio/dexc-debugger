using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Anthropic;
using Anthropic.Models.Messages;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The light agent: it is given a fixed question and answers in a fixed form. It answers questions only. It changes
	/// no definition, and can name nothing that is not on the list.
	/// </summary>
	internal interface IAgingLightAgent
	{
		/// <param name="options">What may be picked, in order.</param>
		/// <param name="screenshot">The PNG of the screen when the question was asked, or null.</param>
		/// <returns>
		/// "choice": the index picked, or -1 when it cannot tell. "danger": the indexes of the options that might spend
		/// money, delete, leave the game, or confirm something that cannot be undone.
		/// </returns>
		Task<JsonObject> Select(string question, IReadOnlyList<string> options, JsonObject observed, byte[] screenshot);

		/// <returns>"match": "match", "mismatch" or "unknown". "where": what does not match, for a mismatch.</returns>
		Task<JsonObject> CompareScreen(JsonObject values, IReadOnlyList<string> operations, byte[] screenshot);
	}

	/// <summary>What the light agent is told and how it must answer. The same for a session that waits and for a model called directly.</summary>
	internal static class AgingLightForm
	{
		public const string Select =
			"You help an automated player get through one screen of a video game. You are given the question, a numbered list of the only "
			+ "operations that can be given, the values read from the game, and usually a screenshot. Pick the one operation that most plausibly "
			+ "moves the game forward the way an ordinary player would. Also list every option that might spend real money or paid currency, delete "
			+ "data, log out, open something outside the game, or confirm something that cannot be undone: a person decides those, so list one "
			+ "whenever you are unsure. If nothing on the list fits, or you cannot tell, answer -1 rather than guess.\n"
			+ "Answer with one JSON object and nothing else: {\"choice\": <index or -1>, \"danger\": [<indexes>], \"reason\": \"<one sentence>\"}";

		public const string Compare =
			"You check an automated player's reading of a video game against a screenshot. You are given the values it read from the game and the "
			+ "operations it believes can be given. Say whether the screenshot agrees with them. Answer \"mismatch\" only for something you can "
			+ "point at: a value shown differently on the screen, or something operable on the screen that is missing from the list. Answer "
			+ "\"unknown\" when the screenshot does not show enough to tell; that is a normal answer, and better than a guess.\n"
			+ "Answer with one JSON object and nothing else: {\"match\": \"match\" | \"mismatch\" | \"unknown\", \"where\": \"<what differs, or empty>\"}";
	}

	/// <summary>
	/// The light agent as a model called directly. Optional: for when an answer is wanted sooner than a session that waits
	/// gives one. This one calls the Anthropic API; another service goes behind the same interface.
	/// </summary>
	internal sealed class AgingLightAgent : IAgingLightAgent
	{
		private readonly IAnthropicClient m_Client;
		private readonly AgingLightSettings m_Settings;

		public AgingLightAgent(AgingLightSettings settings)
		{
			m_Settings = settings;
			// The key comes from the environment, never from a file. With the variable unset the SDK looks for its own credentials.
			var key = string.IsNullOrEmpty(settings.KeyVariable) ? null : Environment.GetEnvironmentVariable(settings.KeyVariable);
			m_Client = string.IsNullOrEmpty(key) ? new AnthropicClient() : new AnthropicClient { ApiKey = key };
			if (!string.IsNullOrEmpty(settings.BaseUrl))
				m_Client = m_Client.WithOptions(options => options with { BaseUrl = settings.BaseUrl });
		}

		public Task<JsonObject> Select(string question, IReadOnlyList<string> options, JsonObject observed, byte[] screenshot)
		{
			var list = string.Join("\n", options.Select((option, index) => index + ": " + option));
			return Ask(AgingLightForm.Select, "Question: " + question + "\n\nOperations:\n" + list + "\n\nObserved:\n" + observed?.ToJsonString(), screenshot);
		}

		public Task<JsonObject> CompareScreen(JsonObject values, IReadOnlyList<string> operations, byte[] screenshot) =>
			Ask(AgingLightForm.Compare, "Values read from the game:\n" + values?.ToJsonString() + "\n\nOperations believed possible:\n" + string.Join("\n", operations), screenshot);

		private async Task<JsonObject> Ask(string system, string text, byte[] screenshot)
		{
			var content = new List<ContentBlockParam>();
			if (screenshot != null)
				content.Add(new ImageBlockParam { Source = new Base64ImageSource { Data = Convert.ToBase64String(screenshot), MediaType = MediaType.ImagePng } });
			content.Add(new TextBlockParam { Text = text });
			var response = await m_Client.Messages.Create(new MessageCreateParams
			{
				Model = m_Settings.Model,
				MaxTokens = m_Settings.MaxTokens,
				System = system,
				// A short, bounded judgment: low effort keeps the game from waiting.
				OutputConfig = new OutputConfig { Effort = Effort.Low },
				Messages = [new UserMessageParam { Content = content }],
			});
			// A declined request has no answer to read. It is not an answer of "cannot tell" from the model, so it is told apart.
			if (response.StopReason == "refusal")
				return new JsonObject { ["refused"] = true };
			var answer = string.Concat(response.Content.Select(block => block.Value).OfType<TextBlock>().Select(block => block.Text));
			return Parse(answer);
		}

		/// <summary>The JSON object in the answer. Models put words around it at times, so the outermost braces are taken.</summary>
		internal static JsonObject Parse(string answer)
		{
			var start = answer.IndexOf('{');
			var end = answer.LastIndexOf('}');
			if (start < 0 || end <= start)
				return new JsonObject { ["unparsed"] = answer };
			try
			{
				return JsonNode.Parse(answer.Substring(start, end - start + 1)) as JsonObject ?? new JsonObject { ["unparsed"] = answer };
			}
			catch (JsonException)
			{
				return new JsonObject { ["unparsed"] = answer };
			}
		}
	}
}
