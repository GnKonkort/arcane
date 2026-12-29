using System.Numerics;
using Content.Goobstation.Shared.Vehicles;
using Content.Server._Citadel.NPC;
using Content.Server.Atmos.EntitySystems;
using Content.Server.Chat.Systems;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Item;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Atmos;
using Content.Shared.Atmos.Components;
using Content.Shared.Buckle;
using Content.Shared.Buckle.Components;
using Content.Shared.Chat;
using Content.Shared.Doors.Components;
using Content.Shared.Damage.Components;
using Content.Shared.Fluids.Components;
using Content.Shared.Humanoid;
using Content.Shared.Interaction;
using Content.Shared.Inventory;
using Content.Shared.Mobs;
using Content.Shared.Mobs.Components;
using Content.Shared.Mobs.Systems;
using Content.Shared.NPC.Components;
using Content.Shared.NPC.Systems;
using Content.Shared.Nutrition;
using Content.Shared.Nutrition.Components;
using Content.Shared.Paper;
using Content.Shared.Pinpointer;
using Content.Shared.Stealth;
using Content.Shared.Stealth.Components;
using Content.Shared.Zombies;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Player;
using Robust.Shared.Prototypes;
using Robust.Shared.Random;
using Robust.Shared.Timing;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Looks, remembers, and reacts so station visitors behave like people already on the station.
/// </summary>
public sealed partial class StationVisitorMindSystem : EntitySystem
{
    private static readonly TimeSpan AmbientCooldown = TimeSpan.FromMinutes(2);
    private const string NanoTrasenFaction = "NanoTrasen";

    // Creatures that scare visitors whatever faction they belong to.
    private static readonly HashSet<string> FearedFauna =
    [
        "MobCobraSpace",
        "MobBearSpace",
        "MobBearGoon",
        "MobSpiderBase",
        "MobSpiderSpace",
        "BaseMobFlesh",
        "BaseMobFleshSalvage",
        "BaseMobCarp",
        "MobCarpSentient",
    ];

    // Tame or player-side members of those families.
    private static readonly HashSet<string> TameFauna =
    [
        "MobSpiderShiva",
        "MobCarpGoldfish",
        "MobBitrunningAvatarBear",
    ];

    private readonly Dictionary<string, bool> _fearedFauna = new();

    [Dependency] private readonly IPrototypeManager _proto = default!;
    [Dependency] private readonly SharedStealthSystem _stealth = default!;

    [Dependency] private readonly IRobustRandom _random = default!;
    [Dependency] private readonly IGameTiming _timing = default!;
    [Dependency] private readonly ChatSystem _chat = default!;
    [Dependency] private readonly RotateToFaceSystem _rotate = default!;
    [Dependency] private readonly EntityLookupSystem _lookup = default!;
    [Dependency] private readonly AtmosphereSystem _atmosphere = default!;
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _maps = default!;
    [Dependency] private readonly SharedBuckleSystem _buckle = default!;
    [Dependency] private readonly InventorySystem _inventory = default!;
    [Dependency] private readonly NpcInventorySystem _npcInventory = default!;
    [Dependency] private readonly SharedIdCardSystem _idCard = default!;
    [Dependency] private readonly StationVisitorSystem _visitors = default!;
    [Dependency] private readonly StationVisitorNeedsSystem _needs = default!;
    [Dependency] private readonly StationVisitorSocialSystem _social = default!;
    [Dependency] private readonly NpcFactionSystem _factions = default!;
    [Dependency] private readonly MobStateSystem _mobState = default!;

    public override void Initialize()
    {
        SubscribeLocalEvent<EntitySpokeEvent>(OnSpoke);
    }

    public void InitializeVisitor(EntityUid uid)
    {
        var mind = EnsureComp<StationVisitorMindComponent>(uid);
        if (mind.ArrivalNoted)
            return;

        mind.NextLook = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(1f, 2f));
        mind.NextReact = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(2f, 4f));
        mind.PauseTravelUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(4f, 8f));
        mind.Activity = StationVisitorActivity.Arriving;
        mind.ActivityUntil = mind.PauseTravelUntil;
    }

    public void NoteSpoke(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return;

        mind.LastSpoke = _timing.CurTime;
        mind.PauseTravelUntil = _timing.CurTime + TimeSpan.FromSeconds(1.6f);
    }

    public bool TryAmbientSpeak(EntityUid uid, string text)
    {
        var mind = EnsureComp<StationVisitorMindComponent>(uid);
        if (_timing.CurTime < mind.NextComplain)
            return false;

        mind.NextComplain = _timing.CurTime + AmbientCooldown;
        Speak(uid, text);
        return true;
    }

    public void Remember(EntityUid uid, string key, string fact)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return;

        mind.Memories[key] = fact;
        mind.LastMemory = fact;
    }

    public bool HoldsTravel(EntityUid uid)
    {
        if (IsAvoidingThreat(uid))
            return false;

        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        if (mind.PauseTravelUntil > _timing.CurTime || mind.Activity == StationVisitorActivity.Arriving)
            return true;

        if (mind.Activity is not (StationVisitorActivity.WaitingOrder or StationVisitorActivity.Reading))
            return false;

        return !(TryComp<StationVisitorNeedsComponent>(uid, out var needs) && needs.Choice == StationVisitorChoice.Clothes && needs.Seeking);
    }

    public void ReleaseForSex(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return;

        mind.PauseTravelUntil = TimeSpan.Zero;
        if (mind.Activity != StationVisitorActivity.Sheltering)
            mind.Activity = StationVisitorActivity.None;
    }

    public bool IsAvoidingThreat(EntityUid uid)
    {
        return TryComp<StationVisitorMindComponent>(uid, out var mind) && mind.AvoidUntil > _timing.CurTime;
    }

    public bool TryAvoidThreat(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (visitor.Leaving)
            return false;

        if (TryComp<StationVisitorSocialComponent>(uid, out var held) && (held.TalkUser != null || held.ErpPartner != null || held.Topic == "Sex" || held.WatchTarget != null))
            return false;

        var mind = EnsureComp<StationVisitorMindComponent>(uid);
        if (!TryComp<StationVisitorSocialComponent>(uid, out var social))
            return false;

        if (_timing.CurTime < mind.NextThreatCheck && mind.Threat == null && mind.ThreatPlace == null)
            return mind.AvoidUntil > _timing.CurTime && visitor.TravelTarget != null;

        mind.NextThreatCheck = _timing.CurTime + TimeSpan.FromSeconds(0.35f);

        if (!TryFindThreat(uid, social, xform, out var threat, out var beast))
        {
            if (mind.ThreatPlace is { } place && (mind.Threat != null || mind.AvoidUntil > _timing.CurTime))
            {
                if (mind.Threat != null)
                    mind.AvoidUntil = _timing.CurTime + TimeSpan.FromSeconds(6);
                mind.Threat = null;
                FleeFromPlace(uid, visitor, mind, xform, place, 6f);
                return mind.AvoidUntil > _timing.CurTime;
            }

            if (mind.AvoidUntil <= _timing.CurTime)
            {
                mind.Threat = null;
                mind.ThreatPlace = null;
                mind.AvoidUntil = TimeSpan.Zero;
            }

            return mind.AvoidUntil > _timing.CurTime && visitor.TravelTarget != null;
        }

        mind.Threat = threat;
        mind.ThreatPlace = Transform(threat).Coordinates;
        mind.LookTarget = threat;
        mind.AvoidUntil = _timing.CurTime + TimeSpan.FromSeconds(6);
        mind.Activity = StationVisitorActivity.SeekingHelp;
        mind.ActivityUntil = mind.AvoidUntil;
        visitor.FollowTarget = null;

        var distance = social.Character switch
        {
            StationVisitorCharacter.Shy => 7.5f,
            StationVisitorCharacter.Aggressive => 5f,
            _ => 6.5f,
        };
        LeaveSeat(uid, visitor);
        FleeFrom(uid, visitor, mind, xform, threat, distance);
        if (Complain(uid, mind, beast ? "station-visitor-mind-beast" : "station-visitor-mind-threat")
            && beast
            && social.Character == StationVisitorCharacter.Shy)
            _chat.TryEmoteWithChat(uid, "Scream", ignoreActionBlocker: true);
        return true;
    }

    public void ReactToAttack(EntityUid uid, EntityUid attacker)
    {
        if (!TryComp<StationVisitorComponent>(uid, out var visitor) || visitor.Leaving)
            return;

        if (!Exists(attacker) || attacker == uid)
            return;

        var mind = EnsureComp<StationVisitorMindComponent>(uid);
        var xform = Transform(uid);
        mind.Threat = attacker;
        mind.LookTarget = attacker;
        mind.AvoidUntil = _timing.CurTime + TimeSpan.FromSeconds(10);
        mind.Activity = StationVisitorActivity.SeekingHelp;
        mind.ActivityUntil = mind.AvoidUntil;
        mind.NextDangerMove = TimeSpan.Zero;
        visitor.FollowTarget = null;
        LeaveSeat(uid, visitor);
        FleeFrom(uid, visitor, mind, xform, attacker, 7f);
    }

    public bool ShouldDelayAlertLeave(EntityUid uid)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind))
            return false;

        if (mind.AlertReactUntil == TimeSpan.Zero)
        {
            mind.AlertReactUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(8f, 14f));
            mind.Activity = StationVisitorActivity.Sheltering;
            return true;
        }

        return _timing.CurTime < mind.AlertReactUntil;
    }

    public void OnNeedCompleted(EntityUid uid, StationVisitorComponent visitor)
    {
        if (visitor.Task is not (StationVisitorTask.ReplaceOrgan or StationVisitorTask.AttachArm or StationVisitorTask.Heal))
            return;

        Speak(uid, Loc.GetString("station-visitor-mind-treated"));
    }

    public bool TryFarewell(EntityUid uid, StationVisitorComponent visitor)
    {
        if (!TryComp<StationVisitorMindComponent>(uid, out var mind) || mind.FarewellDone)
            return false;

        if (!TryComp<StationVisitorSocialComponent>(uid, out var social) || social.Contacts.Count == 0)
            return false;

        mind.FarewellDone = true;
        foreach (var other in _lookup.GetEntitiesInRange<ActorComponent>(Transform(uid).Coordinates, 8f))
        {
            if (!social.Contacts.Contains(Name(other.Owner)))
                continue;

            mind.LookTarget = other.Owner;
            Speak(uid, Loc.GetString(visitor.Recalled ? "station-visitor-mind-recall-bye" : "station-visitor-mind-bye", ("name", Name(other.Owner))));
            return true;
        }

        return false;
    }

    private void OnSpoke(EntitySpokeEvent args)
    {
        var speakerXform = Transform(args.Source);
        var query = EntityQueryEnumerator<StationVisitorMindComponent, StationVisitorComponent, TransformComponent>();
        while (query.MoveNext(out var uid, out var mind, out var visitor, out var xform))
        {
            if (uid == args.Source || visitor.Leaving || xform.MapID != speakerXform.MapID)
                continue;

            if (!_transform.InRange(uid, args.Source, 6f))
                continue;

            mind.LookTarget = args.Source;
        }
    }

    private void UpdateLook(EntityUid uid, StationVisitorMindComponent mind, TransformComponent xform)
    {
        if (_timing.CurTime < mind.NextLook)
            return;

        mind.NextLook = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(1f, 2f));
        if (mind.LookTarget is not { } target || !Exists(target))
        {
            mind.LookTarget = null;
            return;
        }

        _rotate.TryFaceCoordinates(uid, _transform.GetWorldPosition(target));
        _ = xform;
    }

    private bool TryLocalDanger(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (visitor.Leaving)
            return false;

        if (TryComp<FlammableComponent>(uid, out var burning) && burning.OnFire)
        {
            MaybeStepAway(uid, visitor, mind, xform, 4f);
            Complain(uid, mind, "station-visitor-mind-fire");
            mind.Activity = StationVisitorActivity.SeekingHelp;
            mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(6);
            return true;
        }

        foreach (var other in _lookup.GetEntitiesInRange<FlammableComponent>(xform.Coordinates, 3f))
        {
            if (!other.Comp.OnFire || other.Owner == uid)
                continue;

            var delay = social.Character == StationVisitorCharacter.Aggressive ? 1.5f : 0f;
            if (delay > 0f && _random.Prob(0.4f))
                return false;

            MaybeStepAway(uid, visitor, mind, xform, social.Character == StationVisitorCharacter.Aggressive ? 2.5f : 4.5f);
            Complain(uid, mind, "station-visitor-mind-fire");
            return true;
        }

        var air = _atmosphere.GetTileMixture((uid, xform), excite: false);
        var badAir = air == null || air.Pressure < Atmospherics.HazardLowPressure || air.Temperature > Atmospherics.T0C + 60f || air.Temperature < Atmospherics.T0C - 20f;
        if (TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) && humanoid.Species == "Vox" && air != null && air.Pressure < Atmospherics.WarningLowPressure)
            badAir = true;

        if (badAir)
        {
            mind.Activity = StationVisitorActivity.SeekingHelp;
            mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(8);
            if (_timing.CurTime >= mind.NextDangerMove)
            {
                mind.NextDangerMove = _timing.CurTime + TimeSpan.FromSeconds(2);
                if (TrySafeAir(uid, xform, out var safe))
                    visitor.TravelTarget = safe;
                else
                    StepAway(uid, visitor, xform, 5f);
            }

            if (Complain(uid, mind, "station-visitor-mind-air"))
                _chat.TryEmoteWithChat(uid, "Scream", ignoreActionBlocker: true);
            _visitors.SyncVisitor(uid);
            return true;
        }

        foreach (var corpse in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, 5f))
        {
            if (corpse.Owner == uid || corpse.Comp.CurrentState != MobState.Dead)
                continue;

            if (Complain(uid, mind, social.Character == StationVisitorCharacter.Shy ? "station-visitor-mind-corpse-shy" : "station-visitor-mind-corpse"))
                _chat.TryEmoteWithChat(uid, social.Character == StationVisitorCharacter.Shy ? "Scream" : "Sigh", ignoreActionBlocker: true);
            if (social.Character == StationVisitorCharacter.Shy)
                MaybeStepAway(uid, visitor, mind, xform, 4f);
            mind.NextReact = _timing.CurTime + TimeSpan.FromSeconds(12);
            return social.Character == StationVisitorCharacter.Shy;
        }

        // Nearby people and puddles do not pull a visitor off a seat or away from one they chose.
        var seated = IsSeated(uid) || _needs.IsResting(uid);

        if (!seated && _timing.CurTime >= mind.NextPuddle)
        {
            foreach (var puddle in _lookup.GetEntitiesInRange<PuddleComponent>(xform.Coordinates, 0.8f))
            {
                mind.NextPuddle = _timing.CurTime + AmbientCooldown;
                StepAway(uid, visitor, xform, 1.6f);
                Complain(uid, mind, "station-visitor-mind-puddle");
                _ = puddle;
                return true;
            }
        }

        if (!seated && _timing.CurTime >= mind.NextCrowd)
        {
            foreach (var crowd in _lookup.GetEntitiesInRange<HumanoidAppearanceComponent>(xform.Coordinates, social.Character == StationVisitorCharacter.Shy ? 1.3f : 0.85f))
            {
                if (crowd.Owner == uid)
                    continue;

                mind.NextCrowd = _timing.CurTime + TimeSpan.FromSeconds(4);
                StepAway(uid, visitor, xform, social.Character == StationVisitorCharacter.Shy ? 2.2f : 1.2f);
                return true;
            }
        }

        return false;
    }

    private bool TrySpeciesCare(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!TryComp<HumanoidAppearanceComponent>(uid, out var humanoid) || humanoid.Species != "Plasmaman")
            return false;

        var suited = _inventory.TryGetSlotEntity(uid, "jumpsuit", out _)
            && _inventory.TryGetSlotEntity(uid, "head", out _);
        if (suited)
            return false;

        mind.Activity = StationVisitorActivity.SeekingHelp;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(10);
        if (Complain(uid, mind, "station-visitor-mind-plasma"))
            _chat.TryEmoteWithChat(uid, "Scream", ignoreActionBlocker: true);
        if (_visitors.TryBeacon(uid, xform, "station-beacon-service", out var coords))
        {
            visitor.TravelTarget = coords;
            _visitors.SyncVisitor(uid);
        }

        _ = social;
        return true;
    }

    private bool TryInjury(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!TryComp<DamageableComponent>(uid, out var damage) || damage.TotalDamage < 35)
            return false;

        if (visitor.TravelTarget != null && mind.Activity == StationVisitorActivity.SeekingHelp)
            return true;

        if (!_visitors.TryBeacon(uid, xform, "station-beacon-medbay", out var coords)
            && !_visitors.TryBeacon(uid, xform, "station-beacon-medical", out coords))
            return false;

        mind.Activity = StationVisitorActivity.SeekingHelp;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(20);
        visitor.TravelTarget = coords;
        Complain(uid, mind, social.Character is StationVisitorCharacter.Shy or StationVisitorCharacter.Calm
            ? "station-visitor-mind-hurt-shy"
            : "station-visitor-mind-hurt");
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool TryOrderWait(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        if (!visitor.NeedKnown || visitor.Completed || visitor.Leaving)
        {
            if (mind.Activity == StationVisitorActivity.WaitingOrder)
                mind.Activity = StationVisitorActivity.None;
            return false;
        }

        if (visitor.Task is not (StationVisitorTask.Drink or StationVisitorTask.Dish))
            return false;

        var beacon = visitor.Task == StationVisitorTask.Drink ? "station-beacon-bar" : "station-beacon-kitchen";
        if (visitor.TravelTarget == null && _visitors.TryBeacon(uid, xform, beacon, out var coords))
        {
            visitor.TravelTarget = coords;
            _visitors.SyncVisitor(uid);
        }

        if (visitor.TravelTarget is { } travel && xform.Coordinates.TryDistance(EntityManager, travel, out var dist) && dist > 2.2f)
            return true;

        visitor.TravelTarget = null;
        mind.Activity = StationVisitorActivity.WaitingOrder;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(30);
        TrySitNearby(uid, visitor, xform);
        if (_timing.CurTime >= mind.NextAmbient)
        {
            mind.NextAmbient = _timing.CurTime + AmbientCooldown;
            Speak(uid, Loc.GetString(visitor.Task == StationVisitorTask.Drink ? "station-visitor-mind-wait-drink" : "station-visitor-mind-wait-dish"));
        }

        _ = social;
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool TryEscortWait(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, TransformComponent xform)
    {
        if (visitor.Task != StationVisitorTask.Escort || visitor.Completed || visitor.Leaving)
            return false;

        if (!_visitors.TryBeacon(uid, xform, "station-beacon-docking-arm", out var coords)
            && !_visitors.TryBeacon(uid, xform, "station-beacon-evac", out coords))
            return false;

        visitor.TravelTarget = coords;
        mind.Activity = StationVisitorActivity.WaitingOrder;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(24);
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool TryReading(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        var bookworm = StationVisitorPersonality.Has(social.Traits, StationVisitorTrait.Bookworm) || social.Character == StationVisitorCharacter.Shy;
        if (!bookworm || _timing.CurTime < mind.NextReading)
            return false;

        if (!_visitors.NearBeacon(uid, xform, "station-beacon-library", 6f))
            return false;

        EntityUid? book = null;
        foreach (var item in _lookup.GetEntitiesInRange<PaperComponent>(xform.Coordinates, 2.5f))
        {
            book = item.Owner;
            break;
        }

        if (book == null || !_transform.InRange(uid, book.Value, 1.6f))
        {
            if (book != null)
            {
                visitor.TravelTarget = Transform(book.Value).Coordinates;
                _visitors.SyncVisitor(uid);
                return true;
            }

            return false;
        }

        _npcInventory.TryPickupLoose(uid, book.Value);
        TrySitNearby(uid, visitor, xform);
        mind.Activity = StationVisitorActivity.Reading;
        mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(_random.NextFloat(20f, 40f));
        mind.NextReading = mind.ActivityUntil + AmbientCooldown;
        visitor.TravelTarget = null;
        _visitors.SyncVisitor(uid);
        return true;
    }

    private bool TryDress(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social)
    {
        if (social.StoredClothes.Count == 0)
            return false;

        foreach (var item in social.StoredClothes.ToArray())
        {
            if (!_social.CanRecover(uid, item) || !_transform.InRange(uid, item, 16f))
            {
                social.StoredClothes.Remove(item);
                social.StoredSlots.Remove(item);
                continue;
            }

            if (!_npcInventory.IsWornOrCarried(uid, item) && !_transform.InRange(uid, item, 2f))
            {
                var place = Transform(item).Coordinates;
                if (visitor.TravelTarget is not { } current || !current.TryDistance(EntityManager, place, out var away) || away > 3f)
                    visitor.TravelTarget = place;

                if (mind.Activity != StationVisitorActivity.Dressing)
                {
                    mind.Activity = StationVisitorActivity.Dressing;
                    mind.ActivityUntil = _timing.CurTime + TimeSpan.FromSeconds(16);
                }

                _visitors.SyncVisitor(uid);
                return true;
            }

            _social.TryRestoreItem(uid, social, item);
            social.StoredClothes.Remove(item);
            social.StoredSlots.Remove(item);
        }

        mind.Activity = StationVisitorActivity.None;
        return false;
    }

    private bool TryPeople(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, StationVisitorSocialComponent social, TransformComponent xform)
    {
        foreach (var person in _lookup.GetEntitiesInRange<ActorComponent>(xform.Coordinates, 5f))
        {
            if (!_idCard.TryFindIdCard(person.Owner, out var card))
                continue;

            var title = card.Comp.LocalizedJobTitle ?? string.Empty;
            var hurt = TryComp<DamageableComponent>(uid, out var damage) && damage.TotalDamage > 20;
            if (hurt && (title.Contains("Medic", StringComparison.OrdinalIgnoreCase) || title.Contains("Врач", StringComparison.OrdinalIgnoreCase) || title.Contains("Medical", StringComparison.OrdinalIgnoreCase)))
            {
                mind.LookTarget = person.Owner;
                Complain(uid, mind, "station-visitor-mind-medic");
                return true;
            }

            if (title.Contains("Janitor", StringComparison.OrdinalIgnoreCase) || title.Contains("Уборщик", StringComparison.OrdinalIgnoreCase))
            {
                Complain(uid, mind, "station-visitor-mind-janitor");
                return false;
            }
        }

        if (_random.Prob(0.2f))
        {
            foreach (var other in _lookup.GetEntitiesInRange<StationVisitorComponent>(xform.Coordinates, 4f))
            {
                if (other.Owner == uid || other.Comp.Leaving)
                    continue;

                Complain(uid, mind, "station-visitor-mind-rumor");
                mind.LookTarget = other.Owner;
                return false;
            }
        }

        return false;
    }

    private void TryIdleGesture(EntityUid uid, StationVisitorMindComponent mind, StationVisitorSocialComponent social)
    {
        if (!_random.Prob(0.18f))
            return;

        var emote = social.Character switch
        {
            StationVisitorCharacter.Lively => "Laugh",
            StationVisitorCharacter.Cheerful => "Laugh",
            StationVisitorCharacter.Calm => "Sigh",
            StationVisitorCharacter.Shy => "Sigh",
            _ => "Clap",
        };
        _chat.TryEmoteWithChat(uid, emote, ignoreActionBlocker: true);
        mind.LastSpoke = _timing.CurTime;
    }

    private bool TrySafeAir(EntityUid uid, TransformComponent xform, out EntityCoordinates coords)
    {
        coords = xform.Coordinates;
        if (xform.GridUid is { } gridUid && TryComp<MapGridComponent>(gridUid, out var grid))
        {
            var origin = _maps.LocalToTile(gridUid, grid, xform.Coordinates);
            for (var radius = 1; radius <= 6; radius++)
            {
                for (var x = -radius; x <= radius; x++)
                {
                    for (var y = -radius; y <= radius; y++)
                    {
                        if (Math.Max(Math.Abs(x), Math.Abs(y)) != radius)
                            continue;

                        var tile = origin + new Vector2i(x, y);
                        var mix = _atmosphere.GetTileMixture(gridUid, xform.MapUid, tile, false);
                        if (mix == null || mix.Pressure < Atmospherics.WarningLowPressure)
                            continue;

                        coords = _maps.GridTileToLocal(gridUid, grid, tile);
                        return true;
                    }
                }
            }
        }

        foreach (var door in _lookup.GetEntitiesInRange<DoorComponent>(xform.Coordinates, 8f))
        {
            coords = Transform(door.Owner).Coordinates;
            return true;
        }

        return false;
    }

    private bool IsSeated(EntityUid uid)
    {
        return TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } strap && !HasComp<VehicleComponent>(strap);
    }

    private void LeaveSeat(EntityUid uid, StationVisitorComponent visitor)
    {
        _needs.InterruptRest(uid);
        if (!IsSeated(uid))
            return;

        _buckle.TryUnbuckle(uid, uid, popup: false);
        visitor.SitUntil = TimeSpan.Zero;
    }

    private void MaybeStepAway(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, TransformComponent xform, float distance)
    {
        if (_timing.CurTime < mind.NextDangerMove)
            return;

        mind.NextDangerMove = _timing.CurTime + TimeSpan.FromSeconds(2);
        StepAway(uid, visitor, xform, distance);
    }

    private void StepAway(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform, float distance)
    {
        if (_buckle.IsBuckled(uid) && !(TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } strap && HasComp<VehicleComponent>(strap)))
            _buckle.TryUnbuckle(uid, uid, popup: false);

        visitor.SitUntil = TimeSpan.Zero;
        visitor.TravelTarget = xform.Coordinates.Offset(_random.NextVector2(distance * 0.6f, distance));
        visitor.RouteChecked = visitor.TravelTarget;
        visitor.RouteReady = true;
        _visitors.SyncVisitor(uid);
    }

    private void FleeFromPlace(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, TransformComponent xform, EntityCoordinates place, float distance)
    {
        if (_timing.CurTime < mind.NextDangerMove)
            return;

        mind.NextDangerMove = _timing.CurTime + TimeSpan.FromSeconds(1.4f);
        var self = _transform.GetMapCoordinates(uid, xform);
        var other = _transform.ToMapCoordinates(place);
        var delta = self.Position - other.Position;
        var direction = delta.LengthSquared() < 0.04f ? _random.NextAngle().ToVec() : Vector2.Normalize(delta);
        visitor.TravelTarget = _transform.ToCoordinates(new MapCoordinates(self.Position + direction * distance, self.MapId));
        visitor.RouteChecked = visitor.TravelTarget;
        visitor.RouteReady = true;
        _visitors.SyncVisitor(uid);
    }

    private void FleeFrom(EntityUid uid, StationVisitorComponent visitor, StationVisitorMindComponent mind, TransformComponent xform, EntityUid threat, float distance)
    {
        if (_timing.CurTime < mind.NextDangerMove)
            return;

        mind.NextDangerMove = _timing.CurTime + TimeSpan.FromSeconds(1.4f);
        if (_buckle.IsBuckled(uid) && !(TryComp<BuckleComponent>(uid, out var buckle) && buckle.BuckledTo is { } strap && HasComp<VehicleComponent>(strap)))
            _buckle.TryUnbuckle(uid, uid, popup: false);

        visitor.SitUntil = TimeSpan.Zero;
        var self = _transform.GetMapCoordinates(uid, xform);
        var other = _transform.GetMapCoordinates(threat);
        var delta = self.Position - other.Position;
        Vector2 direction;
        if (delta.LengthSquared() < 0.04f)
            direction = _random.NextAngle().ToVec();
        else
            direction = Vector2.Normalize(delta);

        direction = Vector2.Normalize(direction + _random.NextVector2(0.2f));
        visitor.TravelTarget = _transform.ToCoordinates(new MapCoordinates(self.Position + direction * distance, self.MapId));
        visitor.RouteChecked = visitor.TravelTarget;
        visitor.RouteReady = true;
        _visitors.SyncVisitor(uid);
    }

    private bool TryFindThreat(EntityUid uid, StationVisitorSocialComponent social, TransformComponent xform, out EntityUid threat, out bool beast)
    {
        threat = default;
        beast = false;
        var range = social.Character switch
        {
            StationVisitorCharacter.Shy => 11f,
            StationVisitorCharacter.Aggressive => 6.5f,
            _ => 9f,
        };

        var hostiles = new HashSet<EntityUid>();
        foreach (var hostile in _factions.GetNearbyHostiles((uid, CompOrNull<NpcFactionMemberComponent>(uid), CompOrNull<FactionExceptionComponent>(uid)), range))
            hostiles.Add(hostile);

        var best = range * range;
        var found = false;
        foreach (var other in _lookup.GetEntitiesInRange<MobStateComponent>(xform.Coordinates, range))
        {
            if (!IsThreat(uid, other.Owner, hostiles, social, out var otherBeast))
                continue;

            var delta = _transform.GetWorldPosition(other.Owner) - _transform.GetWorldPosition(xform);
            var dist = delta.LengthSquared();
            if (dist >= best)
                continue;

            best = dist;
            threat = other.Owner;
            beast = otherBeast;
            found = true;
        }

        return found;
    }

    private bool IsThreat(EntityUid visitor, EntityUid other, HashSet<EntityUid> hostiles, StationVisitorSocialComponent social, out bool beast)
    {
        beast = false;
        if (other == visitor || !_mobState.IsAlive(other))
            return false;

        if (social.Hostile && social.HostileTarget == other)
            return false;

        if (HasComp<StationVisitorComponent>(other))
            return false;

        if (hostiles.Contains(other) || HasComp<ZombieComponent>(other))
        {
            beast = !HasComp<HumanoidAppearanceComponent>(other) || HasComp<ZombieComponent>(other);
            return true;
        }

        if (HasComp<HumanoidAppearanceComponent>(other))
            return false;

        if (IsFearedFauna(other))
        {
            beast = true;
            return true;
        }

        if (HasComp<ItemComponent>(other))
            return false;

        if (!HuntsVisitor(visitor, other))
            return false;

        beast = true;
        return true;
    }

    private bool IsCloaked(EntityUid other)
    {
        // Stealth does not hide a creature until its visibility has dropped.
        return TryComp<StealthComponent>(other, out var stealth)
            && stealth.Enabled
            && _stealth.GetVisibility(other, stealth) <= stealth.ExamineThreshold;
    }

    private bool IsFearedFauna(EntityUid other)
    {
        if (Prototype(other)?.ID is not { } id)
            return false;

        if (_fearedFauna.TryGetValue(id, out var feared))
            return feared;

        foreach (var (parent, _) in _proto.EnumerateAllParents<EntityPrototype>(id, true))
        {
            if (TameFauna.Contains(parent))
            {
                feared = false;
                break;
            }

            if (FearedFauna.Contains(parent))
                feared = true;
        }

        _fearedFauna[id] = feared;
        return feared;
    }

    /// <summary>
    /// Passive animals and station pets inherit melee attacks and neutral factions,
    /// so only a creature that is actually hostile to this visitor counts.
    /// </summary>
    private bool HuntsVisitor(EntityUid visitor, EntityUid other)
    {
        if (IsCloaked(other))
            return false;

        if (_factions.IsIgnored(visitor, other))
            return false;

        if (TryComp<FactionExceptionComponent>(other, out var exception))
        {
            if (_factions.IsIgnored((other, exception), visitor))
                return false;

            foreach (var target in _factions.GetHostiles((other, exception)))
            {
                if (target == visitor)
                    return true;
            }
        }

        if (!TryComp<NpcFactionMemberComponent>(other, out var theirs))
            return false;

        if (!TryComp<NpcFactionMemberComponent>(visitor, out var ours) || ours.Factions.Count == 0)
            return _factions.IsFactionHostile(NanoTrasenFaction, (other, theirs));

        if (_factions.IsEntityFriendly((other, theirs), (visitor, ours)))
            return false;

        foreach (var faction in ours.Factions)
        {
            if (_factions.IsFactionHostile(faction, (other, theirs)))
                return true;
        }

        return false;
    }

    private void TrySitNearby(EntityUid uid, StationVisitorComponent visitor, TransformComponent xform)
    {
        if (_buckle.IsBuckled(uid))
            return;

        foreach (var strap in _lookup.GetEntitiesInRange<StrapComponent>(xform.Coordinates, 2.5f))
        {
            if (strap.Comp.BuckledEntities.Count > 0 || HasComp<VehicleComponent>(strap))
                continue;

            if (_buckle.TryBuckle(uid, uid, strap, popup: false))
            {
                visitor.SitUntil = _timing.CurTime + TimeSpan.FromSeconds(20);
                return;
            }
        }
    }

    private bool Complain(EntityUid uid, StationVisitorMindComponent mind, string key)
    {
        if (_timing.CurTime < mind.NextComplain)
            return false;

        mind.NextComplain = _timing.CurTime + AmbientCooldown;
        Speak(uid, Loc.GetString(key));
        return true;
    }

    private void Speak(EntityUid uid, string text)
    {
        _chat.TrySendInGameICMessage(uid, text, InGameICChatType.Speak, false, checkRadioPrefix: false, ignoreActionBlocker: true);
        NoteSpoke(uid);
    }
}
