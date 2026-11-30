using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Logging;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The door of the control side: the page a person watches and directs from, and what agents call. Every call
	/// carries a credential, and what it may do is decided by the role of the credential.
	/// </summary>
	internal sealed class AgingServer : IAsyncDisposable
	{
		public const string TokenHeader = "X-Dexc-Aging-Token";

		private readonly WebApplication m_App;
		private readonly AgingControl m_Control;
		private readonly string m_Records;

		public AgingServer(AgingControl control, AgingWaitingLight light, int port, string pages, string records)
		{
			m_Control = control;
			m_Records = records;
			var builder = WebApplication.CreateSlimBuilder();
			builder.Logging.ClearProviders();
			builder.WebHost.UseKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));
			m_App = builder.Build();
			m_App.MapGet("/api/aging/view", (HttpContext context) => As(context, "human", "lead") ? Json(m_Control.View()) : Results.Unauthorized());
			m_App.MapPost("/api/aging/directive", async (HttpContext context) =>
			{
				var role = Role(context);
				return role == null ? Results.Unauthorized() : Json(m_Control.Directive(role, await Body(context)));
			});
			m_App.MapPost("/api/aging/answer", async (HttpContext context) =>
			{
				if (!As(context, "human"))
					return Results.Unauthorized();
				var body = await Body(context);
				return Json(m_Control.AnswerAsHuman((string)body["id"], (string)body["answer"]));
			});
			m_App.MapPost("/api/aging/approve", async (HttpContext context) =>
			{
				if (!As(context, "human"))
					return Results.Unauthorized();
				var body = await Body(context);
				return Json(body["path"] != null ? m_Control.ApprovePath((string)body["path"]) : m_Control.Approve((string)body["id"], (bool?)body["approve"] ?? true));
			});
			m_App.MapPost("/api/aging/request", async (HttpContext context) =>
				As(context, "human") ? Json(m_Control.RequestFromHuman((string)(await Body(context))["text"])) : Results.Unauthorized());
			m_App.MapPost("/api/aging/submit", async (HttpContext context) =>
			{
				if (!As(context, "human"))
					return Results.Unauthorized();
				var body = await Body(context);
				return Json(m_Control.SubmitAsHuman((string)body["id"], (string)body["folder"]));
			});
			m_App.MapPost("/api/aging/certify", async (HttpContext context) =>
			{
				if (!As(context, "human"))
					return Results.Unauthorized();
				var body = await Body(context);
				return Json(m_Control.Certify((int?)body["candidate"] ?? -1, (string)body["state"]));
			});
			m_App.MapPost("/api/aging/observe", (HttpContext context) => Json(m_Control.Observe(Token(context))));
			m_App.MapGet("/api/aging/shot", (HttpContext context, string name) =>
			{
				if (!As(context, "human", "lead") || name == null || name != Path.GetFileName(name) || !name.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
					return Results.Unauthorized();
				var path = Path.Combine(m_Records, name);
				return File.Exists(path) ? Results.File(path, "image/png") : Results.NotFound();
			});
			// A POST, as the agent's wait of the dashboard is: a page elsewhere must not be able to take a question.
			m_App.MapPost("/api/aging/light/next", async (HttpContext context, double? timeout) =>
			{
				if (light == null || !As(context, "light"))
					return Results.Unauthorized();
				try
				{
					var next = await light.Next(TimeSpan.FromSeconds(Math.Clamp(timeout ?? 90, 0, 300)), context.RequestAborted);
					return next == null ? Results.NoContent() : Json(next);
				}
				catch (OperationCanceledException)
				{
					return Results.NoContent();
				}
			});
			m_App.MapPost("/api/aging/light/answer", async (HttpContext context) =>
			{
				if (light == null || !As(context, "light"))
					return Results.Unauthorized();
				var body = await Body(context);
				return Json(new JsonObject { ["ok"] = light.Answer((string)body["id"], body["answer"] as JsonObject) });
			});
			if (Directory.Exists(pages))
			{
				var files = new PhysicalFileProvider(pages);
				m_App.UseDefaultFiles(new DefaultFilesOptions { FileProvider = files });
				m_App.UseStaticFiles(new StaticFileOptions { FileProvider = files });
			}
		}

		public Task Start() => m_App.StartAsync();

		public string Url => m_App.Urls.First().Replace("[::1]", "127.0.0.1").TrimEnd('/') + "/";

		public ValueTask DisposeAsync() => m_App.DisposeAsync();

		private static string Token(HttpContext context) =>
			context.Request.Headers.TryGetValue(TokenHeader, out var header) ? header.ToString() : context.Request.Query["token"].ToString();

		private string Role(HttpContext context) => m_Control.RoleOf(Token(context));

		private bool As(HttpContext context, params string[] roles) => roles.Contains(Role(context));

		private static IResult Json(JsonNode node) => Results.Text(node.ToJsonString(), "application/json");

		private static async Task<JsonObject> Body(HttpContext context)
		{
			using var reader = new StreamReader(context.Request.Body);
			var text = await reader.ReadToEndAsync();
			return text.Length == 0 ? new JsonObject() : JsonNode.Parse(text) as JsonObject ?? new JsonObject();
		}
	}
}
