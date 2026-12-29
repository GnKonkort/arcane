// SPDX-License-Identifier: AGPL-3.0-or-later

using Content.Goobstation.Common.Speech;
using Content.Server.Speech.EntitySystems;
using Content.Shared.Speech;
using Robust.Shared.Random;

namespace Content.Goobstation.Server.Speech;

public sealed partial class BoganAccentSystem : EntitySystem
{
    [Dependency] private IRobustRandom _random = default!;
    [Dependency] private ReplacementAccentSystem _replacement = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<BoganAccentComponent, AccentGetEvent>(OnAccent);
    }

    private void OnAccent(EntityUid uid, BoganAccentComponent component, AccentGetEvent args)
    {
        var message = args.Message;

        // модифицированно Citadel: an empty line has no first letter to change.
        if (string.IsNullOrEmpty(message))
            return;

        message = _replacement.ApplyReplacements(message, "bogan");

        // модифицированно Citadel: a replacement can leave nothing behind.
        if (string.IsNullOrEmpty(message))
        {
            args.Message = string.Empty;
            return;
        }

        // Prefix
        if (_random.Prob(0.15f))
        {
            var pick = _random.Next(1, 4);

            // Reverse sanitize capital
            message = RecaseFirst(message, upper: false);
            message = Loc.GetString($"accent-bogan-prefix-{pick}") + " " + message;
        }

        // Sanitize capital again, in case we substituted a word that should be capitalized
        message = RecaseFirst(message, upper: true);

        // Suffixes
        if (_random.Prob(0.3f))
        {
            var pick = _random.Next(1, 5);
            message += Loc.GetString($"accent-bogan-suffix-{pick}");
        }

        args.Message = message;
    }

    // модифицированно Citadel
    private static string RecaseFirst(string message, bool upper)
    {
        if (message.Length == 0)
            return message;

        var first = message[0].ToString();
        return (upper ? first.ToUpper() : first.ToLower()) + message[1..];
    }
};
