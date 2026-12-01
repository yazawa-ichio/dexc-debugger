using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Dexc.Autopilot;
using NUnit.Framework;

namespace DexcDebugger.Tests.Editor
{
	public sealed class DexcAutopilotServerTests
	{
		private const string Token = "test-token";

		private sealed class Operations : IAutopilotOperations
		{
			public string Seen;

			public IDictionary<string, object> Handle(string operation, byte[] payload)
			{
				Seen = operation + "|" + (payload != null ? Encoding.UTF8.GetString(payload) : null);
				return new Dictionary<string, object> { ["ok"] = true, ["from"] = "operations" };
			}
		}

		private AutopilotServer m_Server;
		private int m_Port;

		[SetUp]
		public void SetUp()
		{
			var probe = new TcpListener(IPAddress.Loopback, 0);
			probe.Start();
			m_Port = ((IPEndPoint)probe.LocalEndpoint).Port;
			probe.Stop();
			Directory.CreateDirectory(Path.GetDirectoryName(AutopilotServer.EditorLaunchFile));
			File.WriteAllLines(AutopilotServer.EditorLaunchFile, new[]
			{
				"-dexc-autopilot-token", Token, "-dexc-autopilot-port", m_Port.ToString(CultureInfo.InvariantCulture),
			});
		}

		[TearDown]
		public void TearDown()
		{
			m_Server?.Dispose();
			File.Delete(AutopilotServer.EditorLaunchFile);
		}

		private string Send(string line)
		{
			var reply = Task.Run(() =>
			{
				using (var client = new TcpClient())
				{
					client.Connect(IPAddress.Loopback, m_Port);
					var stream = client.GetStream();
					var bytes = Encoding.UTF8.GetBytes(line + "\n");
					stream.Write(bytes, 0, bytes.Length);
					return new StreamReader(stream, Encoding.UTF8).ReadLine();
				}
			});
			for (var attempt = 0; attempt < 500 && !reply.IsCompleted; attempt++)
			{
				m_Server.Pump();
				Thread.Sleep(10);
			}

			Assert.That(reply.IsCompleted, Is.True, "The server did not reply.");
			return reply.Result;
		}

		[Test]
		public void TheEditorStartsTheServerFromTheLaunchFile()
		{
			var runner = new AutopilotRunner<AutopilotContext>(new AutopilotContext(), "Entry");

			m_Server = AutopilotServer.TryStart(runner);

			Assert.That(m_Server, Is.Not.Null);
			Assert.That(Send(Token + " status"), Does.Contain("\"loadCount\""));
		}

		[Test]
		public void WithoutALaunchFileTheServerStaysClosed()
		{
			File.Delete(AutopilotServer.EditorLaunchFile);

			m_Server = AutopilotServer.TryStart(new AutopilotRunner<AutopilotContext>(new AutopilotContext(), "Entry"));

			Assert.That(m_Server, Is.Null);
		}

		[Test]
		public void AnAddedPrefixTakesItsOperations()
		{
			var operations = new Operations();
			m_Server = AutopilotServer.TryStart(new AutopilotRunner<AutopilotContext>(new AutopilotContext(), "Entry"));
			m_Server.AddOperations("aging", operations);

			var reply = Send(Token + " aging:answer:7 " + System.Convert.ToBase64String(Encoding.UTF8.GetBytes("yes")));

			Assert.That(operations.Seen, Is.EqualTo("aging:answer:7|yes"));
			Assert.That(reply, Does.Contain("\"from\":\"operations\""));
			Assert.That(Send(Token + " status"), Does.Contain("\"loadCount\""));
		}
	}
}
