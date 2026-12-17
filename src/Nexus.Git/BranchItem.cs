// Copyright (c) Files Community
// Licensed under the MIT License.

namespace Nexus.Git
{
	public record BranchItem(string Name, bool IsHead, bool IsRemote, int? AheadBy, int? BehindBy);
}
