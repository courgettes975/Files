// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Nexus.Search.Tags
{
	public sealed class TagQueryExpression
	{
		public List<List<TagTerm>> OrGroups { get; set; } = new();
	}
}
