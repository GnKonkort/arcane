// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Shared._Citadel.Visitors;
using Content.Shared.Pinpointer;
using JetBrains.Annotations;
using Robust.Client.UserInterface;

namespace Content.Client.Pinpointer.UI;

[UsedImplicitly]
public sealed class NavMapBeaconBoundUserInterface : BoundUserInterface
{
    [ViewVariables]
    private NavMapBeaconWindow? _window;

    public NavMapBeaconBoundUserInterface(EntityUid owner, Enum uiKey) : base(owner, uiKey)
    {
    }

    protected override void Open()
    {
        base.Open();
        _window = this.CreateWindow<NavMapBeaconWindow>();

        if (EntMan.TryGetComponent(Owner, out NavMapBeaconComponent? beacon))
        {
            var purpose = EntMan.TryGetComponent(Owner, out StationVisitorBeaconComponent? visitorBeacon)
                ? visitorBeacon.Purpose
                : StationVisitorBeaconPurpose.None;
            _window.SetEntity(Owner, beacon, purpose, visitorBeacon?.Secondary ?? false);
        }

        _window.OnApplyButtonPressed += (label, enabled, color, purpose, secondary) =>
        {
            SendMessage(new NavMapBeaconConfigureBuiMessage(label, enabled, color));
            SendMessage(new StationVisitorBeaconPurposeMessage(purpose, secondary));
        };
    }
}