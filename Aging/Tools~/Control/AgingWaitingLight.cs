using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace Dexc.Aging.Control
{
	/// <summary>
	/// The light agent as a session that waits: an agent the operator keeps running takes the next question, looks at
	/// the screenshot, and answers. The control side names no model; which one waits is the operator's choice. A question
	/// stays until it is answered or replaced by the next of its kind, so a session that stopped loses nothing.
	/// </summary>
	internal sealed class AgingWaitingLight : IAgingLightAgent
	{
		private sealed class Question
		{
			public string Id;
			public string Kind;
			public JsonObject Body;
			public string Shot;
			public TaskCompletionSource<JsonObject> Answer;
		}

		private readonly object m_Gate = new object();
		private readonly List<Question> m_Open = new List<Question>();
		private readonly string m_Folder;
		private int m_Count;

		/// <param name="folder">Where the screenshots of open questions are kept for the session to read.</param>
		public AgingWaitingLight(string folder)
		{
			m_Folder = folder;
			if (Directory.Exists(folder))
				Directory.Delete(folder, true);
		}

		public Task<JsonObject> Select(string question, IReadOnlyList<string> options, JsonObject observed, byte[] screenshot) =>
			Ask("select", new JsonObject
			{
				["instruction"] = AgingLightForm.Select, ["question"] = question, ["options"] = new JsonArray(options.Select(option => (JsonNode)option).ToArray()),
				["observed"] = observed?.DeepClone(),
			}, screenshot);

		public Task<JsonObject> CompareScreen(JsonObject values, IReadOnlyList<string> operations, byte[] screenshot) =>
			Ask("screen", new JsonObject
			{
				["instruction"] = AgingLightForm.Compare, ["values"] = values?.DeepClone(), ["operations"] = new JsonArray(operations.Select(operation => (JsonNode)operation).ToArray()),
			}, screenshot);

		private Task<JsonObject> Ask(string kind, JsonObject body, byte[] screenshot)
		{
			lock (m_Gate)
			{
				// The control side asks one question of a kind at a time: an older one of the kind is no longer wanted.
				foreach (var old in m_Open.Where(open => open.Kind == kind).ToList())
					Close(old);
				var question = new Question { Id = "q" + ++m_Count, Kind = kind, Body = body, Answer = new TaskCompletionSource<JsonObject>(TaskCreationOptions.RunContinuationsAsynchronously) };
				if (screenshot != null)
				{
					Directory.CreateDirectory(m_Folder);
					question.Shot = Path.Combine(m_Folder, question.Id + ".png");
					File.WriteAllBytes(question.Shot, screenshot);
				}

				m_Open.Add(question);
				return question.Answer.Task;
			}
		}

		private void Close(Question question)
		{
			m_Open.Remove(question);
			if (question.Shot != null && File.Exists(question.Shot))
				File.Delete(question.Shot);
		}

		/// <summary>The questions nobody answered yet, oldest first, for the page.</summary>
		public JsonArray Open()
		{
			lock (m_Gate)
				return new JsonArray(m_Open.Select(question => (JsonNode)Describe(question)).ToArray());
		}

		private static JsonObject Describe(Question question)
		{
			var described = (JsonObject)question.Body.DeepClone();
			described["id"] = question.Id;
			described["kind"] = question.Kind;
			described["screenshot"] = question.Shot;
			return described;
		}

		/// <summary>
		/// The oldest open question, or null when none came in time. Taking one does not take it away: it is given again
		/// until it is answered, so a session that took it and stopped does not leave it stuck.
		/// </summary>
		public async Task<JsonObject> Next(TimeSpan wait, CancellationToken cancel)
		{
			var until = DateTime.UtcNow + wait;
			while (true)
			{
				lock (m_Gate)
				{
					if (m_Open.Count > 0)
						return Describe(m_Open[0]);
				}

				if (DateTime.UtcNow >= until)
					return null;
				await Task.Delay(200, cancel);
			}
		}

		/// <returns>False when the question is not open any more: it was answered, or another one took its place.</returns>
		public bool Answer(string id, JsonObject answer)
		{
			lock (m_Gate)
			{
				var question = m_Open.FirstOrDefault(open => open.Id == id);
				if (question == null || answer == null)
					return false;
				Close(question);
				question.Answer.SetResult((JsonObject)answer.DeepClone());
				return true;
			}
		}
	}
}
