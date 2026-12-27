using Content.Shared._Citadel.Stains;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Stains;

public sealed class BodyStainSystem : EntitySystem
{
    [Dependency] private readonly IGameTiming _timing = default!;

    public override void Update(float frameTime)
    {
        var now = _timing.CurTime;
        var query = EntityQueryEnumerator<BodyWetComponent>();
        while (query.MoveNext(out var uid, out var wet))
        {
            if (wet.DryAt > now)
                continue;

            RemCompDeferred<BodyWetComponent>(uid);
        }
    }
}
