// Copyright (c) NEXUS
// Licensed under the MIT License.

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Nexus.Cloud.Tests;

[TestClass]
public sealed class RemoteTrustTests
{
	[TestMethod]
	public void SystemTrustedNeedsNoPrompt()
	{
		var gate = new RemoteTrustGate(new RemoteConnection { Host = "h" }, _ => throw new AssertFailedException("prompted"));
		Assert.IsTrue(gate.Check("SHA256:AA", trustedBySystem: true));
		Assert.IsNull(gate.NewTrustedFingerprint);
	}

	[TestMethod]
	public void KnownFingerprintIsTrusted()
	{
		var gate = new RemoteTrustGate(new RemoteConnection { Host = "h", TrustedFingerprint = "SHA256:AA" }, null);
		Assert.IsTrue(gate.Check("SHA256:AA", trustedBySystem: false));
	}

	[TestMethod]
	public void UnknownFingerprintWithoutPromptIsRefused()
	{
		var gate = new RemoteTrustGate(new RemoteConnection { Host = "h" }, null);
		Assert.IsFalse(gate.Check("SHA256:AA", trustedBySystem: false));
	}

	[TestMethod]
	public void ChangedKeyIsReportedAndRemembered()
	{
		RemoteTrustRequest? asked = null;
		var gate = new RemoteTrustGate(new RemoteConnection { Host = "h", TrustedFingerprint = "SHA256:AA" }, request =>
		{
			asked = request;
			return true;
		});

		Assert.IsTrue(gate.Check("SHA256:BB", trustedBySystem: false));
		Assert.IsNotNull(asked);
		Assert.IsTrue(asked.HasChanged);
		Assert.AreEqual("SHA256:BB", gate.NewTrustedFingerprint);

		asked = null;
		Assert.IsTrue(gate.Check("SHA256:BB", trustedBySystem: false));
		Assert.IsNull(asked);
	}

	[TestMethod]
	public void RefusedKeyIsNotRemembered()
	{
		var gate = new RemoteTrustGate(new RemoteConnection { Host = "h" }, _ => false);
		Assert.IsFalse(gate.Check("SHA256:AA", trustedBySystem: false));
		Assert.IsNull(gate.NewTrustedFingerprint);
	}
}
