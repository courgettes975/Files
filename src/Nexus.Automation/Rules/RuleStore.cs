// Copyright (c) NEXUS
// Licensed under the MIT License.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Nexus.Automation.Rules
{
	/// <summary>
	/// Saves the rules in rules.json.
	/// </summary>
	public sealed class RuleStore(string folder)
	{
		private readonly string _path = Path.Combine(folder, "rules.json");

		public List<AutomationRule> Load()
		{
			try
			{
				if (!File.Exists(_path))
					return [];

				using var stream = File.OpenRead(_path);
				return JsonSerializer.Deserialize(stream, RuleJsonContext.Default.ListAutomationRule) ?? [];
			}
			catch (JsonException)
			{
				return [];
			}
		}

		public void Save(IEnumerable<AutomationRule> rules)
		{
			Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
			var temp = _path + ".tmp";
			using (var stream = File.Create(temp))
				JsonSerializer.Serialize(stream, rules.ToList(), RuleJsonContext.Default.ListAutomationRule);

			File.Move(temp, _path, true);
		}
	}
}
