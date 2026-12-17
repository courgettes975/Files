// Copyright (c) Files Community
// Licensed under the MIT License.

using System.Collections.Generic;
using System.Linq;

namespace Nexus.Automation.CommandLine
{
	/// <summary>
	/// Represents a parsed command node on Windows.
	/// </summary>
	public sealed class ParsedCommand
	{
		/// <summary>
		/// Gets or sets parsed command type.
		/// </summary>
		public ParsedCommandType Type { get; set; }

		/// <summary>
		/// Gets or sets list of arguments.
		/// </summary>
		public List<string> Args { get; set; }

		/// <summary>
		/// Gets first argument item.
		/// </summary>
		public string Payload
			=> Args.FirstOrDefault(string.Empty);

		/// <summary>
		/// Initialize a parsed command class.
		/// </summary>
		public ParsedCommand()
		{
			Args = [];
		}
	}
}
