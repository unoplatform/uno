// Copyright (c) Microsoft Corporation. All rights reserved.
// Licensed under the MIT License. See LICENSE in the project root for license information.
// MUX Reference PersonPictureAutomationPeer.cpp

using Microsoft.UI.Xaml.Controls;

namespace Microsoft.UI.Xaml.Automation.Peers;

partial class PersonPictureAutomationPeer
{
	/// <summary>
	/// Initializes a new instance of the PersonPictureAutomationPeer class.
	/// </summary>
	/// <param name="owner">The PersonPicture control instance to create the peer for.</param>
	public PersonPictureAutomationPeer(PersonPicture owner) : base(owner)
	{
	}

	//IAutomationPeerOverrides

	protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Text;

	protected override string GetClassNameCore() => typeof(PersonPicture).FullName!;
}
