using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using UnityEngine;

namespace Dexc.Aging
{
	/// <summary>Writes JSON. Small on purpose: the records and the replies are maps, lists, text and numbers.</summary>
	internal static class AgingJson
	{
		public static string Write(object value)
		{
			var builder = new StringBuilder();
			Write(builder, value);
			return builder.ToString();
		}

		private static void Write(StringBuilder builder, object value)
		{
			switch (value)
			{
				case null:
					builder.Append("null");
					break;
				case bool flag:
					builder.Append(flag ? "true" : "false");
					break;
				case string text:
					WriteString(builder, text);
					break;
				case float number:
					builder.Append(float.IsNaN(number) || float.IsInfinity(number) ? "null" : number.ToString("R", CultureInfo.InvariantCulture));
					break;
				case IDictionary map:
					builder.Append('{');
					var firstKey = true;
					foreach (DictionaryEntry entry in map)
					{
						if (!firstKey)
							builder.Append(',');
						firstKey = false;
						WriteString(builder, entry.Key.ToString());
						builder.Append(':');
						Write(builder, entry.Value);
					}

					builder.Append('}');
					break;
				case IEnumerable list:
					builder.Append('[');
					var firstItem = true;
					foreach (var item in list)
					{
						if (!firstItem)
							builder.Append(',');
						firstItem = false;
						Write(builder, item);
					}

					builder.Append(']');
					break;
				case Enum name:
					WriteString(builder, name.ToString());
					break;
				case IFormattable number:
					builder.Append(number.ToString(null, CultureInfo.InvariantCulture));
					break;
				default:
					WriteString(builder, value.ToString());
					break;
			}
		}

		private static void WriteString(StringBuilder builder, string text)
		{
			builder.Append('"');
			foreach (var character in text)
			{
				if (character == '"' || character == '\\')
					builder.Append('\\').Append(character);
				else if (character < ' ')
					builder.Append("\\u").Append(((int)character).ToString("x4", CultureInfo.InvariantCulture));
				else
					builder.Append(character);
			}

			builder.Append('"');
		}
	}

	/// <summary>
	/// The record of a run: one JSON object on each line, written as it happens so that a game that stops answering
	/// leaves everything up to then. Without a folder it keeps the last lines in memory only.
	/// </summary>
	internal sealed class AgingRecorder : IDisposable
	{
		private const int KeptLines = 4000;

		private readonly StreamWriter m_Writer;
		private readonly Queue<string> m_Recent = new Queue<string>();
		private long m_Sequence;

		/// <param name="folder">Null to keep the record in memory only.</param>
		public AgingRecorder(string folder)
		{
			if (string.IsNullOrEmpty(folder))
				return;
			Directory.CreateDirectory(folder);
			Folder = folder;
			var path = Path.Combine(folder, "record-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture) + ".jsonl");
			m_Writer = new StreamWriter(path, false, new UTF8Encoding(false)) { AutoFlush = true };
		}

		public string Folder { get; }

		public IEnumerable<string> Recent => m_Recent;

		/// <param name="pairs">Names and values in turn.</param>
		public void Write(string kind, params object[] pairs)
		{
			var entry = new Dictionary<string, object>
			{
				["seq"] = ++m_Sequence,
				["time"] = Math.Round(Time.realtimeSinceStartupAsDouble, 3),
				["frame"] = Time.frameCount,
				["kind"] = kind,
			};
			for (var index = 0; index + 1 < pairs.Length; index += 2)
				entry[(string)pairs[index]] = pairs[index + 1];
			var line = AgingJson.Write(entry);
			m_Recent.Enqueue(line);
			if (m_Recent.Count > KeptLines)
				m_Recent.Dequeue();
			m_Writer?.WriteLine(line);
		}

		public void Dispose() => m_Writer?.Dispose();
	}
}
