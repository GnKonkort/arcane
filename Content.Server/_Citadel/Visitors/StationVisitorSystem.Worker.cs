using Content.Server._Citadel.NPC;
using Content.Shared._Arcane.ERP;
using Content.Shared._Citadel.Calls;
using Content.Shared._Citadel.Visitors;
using Content.Shared.Access.Components;
using Content.Shared.Access.Systems;
using Content.Shared.Humanoid;
using Content.Shared.Humanoid.Prototypes;
using Content.Shared.Preferences;
using Robust.Shared.Enums;
using Robust.Shared.Map;
using Robust.Shared.Random;

namespace Content.Server._Citadel.Visitors;

/// <summary>
/// Hired workers. They have the body, the walk, and the speech of a visitor, and a job instead of the needs of a guest.
/// </summary>
public sealed partial class StationVisitorSystem
{
    private const int WorkerAgeFrom = 22;
    private const int WorkerAgeTo = 45;
    private const string EveryDoor = "AllAccess";

    [Dependency] private readonly CallWorkerSystem _workers = default!;
    [Dependency] private readonly SharedAccessSystem _access = default!;

    public EntityUid? SpawnWorker(EntityCoordinates coordinates, EntityUid station, StationCallWork work)
    {
        var profile = WorkerProfile(work);
        if (!_proto.TryIndex<SpeciesPrototype>(profile.Species, out var species))
            return null;

        var uid = SpawnAtPosition(species.Prototype, coordinates);
        _humanoid.LoadProfile(uid, profile);
        var name = work.Name is { } known ? Loc.GetString(known) : profile.Name;
        _meta.SetEntityName(uid, name);

        // The role comes first, so nothing below takes the worker for a guest.
        _workers.Hire(uid, work.Role);
        var visitor = EnsureComp<StationVisitorComponent>(uid);
        visitor.ArrivedAt = _timing.CurTime;
        visitor.Station = station;
        visitor.JobName = Loc.GetString(work.Title);
        visitor.NeedKnown = true;
        visitor.Completed = true;
        visitor.Paid = true;
        visitor.PopularitySettled = true;

        _spawning.EquipStartingGear(uid, profile.Sex == Sex.Female && work.GearFemale is { } dress ? dress : work.Gear, raiseEvent: false);
        GiveUnderwear(uid);
        if (_inventory.TryGetSlotEntity(uid, "id", out var idSlot) && _idCard.TryGetIdCard(idSlot.Value, out var card))
        {
            _idCard.TryChangeFullName(card.Owner, name, card.Comp);
            _idCard.TryChangeJobTitle(card.Owner, visitor.JobName, card.Comp);
        }

        if (work.FullAccess)
        {
            EnsureComp<AccessComponent>(uid);
            _access.TryAddGroups(uid, [EveryDoor]);
        }

        SetupNpc(uid);

        // Service doors are what the work needs, so they are not avoided.
        if (TryComp<Content.Server.NPC.HTN.HTNComponent>(uid, out var htn))
            htn.Blackboard.Remove<bool>(Content.Server.NPC.NPCBlackboard.NavPreferPublic);
        _social.InitializeVisitor(uid, station);
        _personality.InitializeVisitor(uid, visitor.JobId);

        // At work there is no place for the habits of a drunkard or a brawler.
        if (TryComp<StationVisitorSocialComponent>(uid, out var social))
        {
            social.Horny = false;
            social.Character = StationVisitorCharacter.Calm;
            social.Traits = default;
        }

        _mind.InitializeVisitor(uid);
        _needs.InitializeVisitor(uid);
        _persona.InitializeVisitor(uid);
        return uid;
    }

    /// <summary>
    /// Lets go of whatever the worker holds before it disappears.
    /// </summary>
    public void DismissWorker(EntityUid uid)
    {
        if (!HasComp<CallWorkerComponent>(uid))
            return;

        _workers.Finish(uid);
        _social.EndCompany(uid);
        StandUpWorker(uid);
    }

    private void StandUpWorker(EntityUid uid)
    {
        if (TryComp<StationVisitorComponent>(uid, out var visitor))
            StandUp((uid, visitor));
    }

    private HumanoidCharacterProfile WorkerProfile(StationCallWork work)
    {
        // A plasmaman burns in any uniform but its own, and there is none for these jobs.
        var profile = _presets.RandomProfile();
        for (var i = 0; i < 50 && (profile.Species == "Plasmaman" || work.OnlyWomen && !CanBeWoman(profile.Species)); i++)
        {
            profile = _presets.RandomProfile();
        }

        if (work.OnlyWomen)
        {
            if (!CanBeWoman(profile.Species))
                profile = HumanoidCharacterProfile.RandomWithSpecies("Human");
            profile = profile.WithSex(Sex.Female).WithGender(Gender.Female).WithName(HumanoidCharacterProfile.GetName(profile.Species, Gender.Female));
            profile.Appearance = profile.Appearance.WithFacialHairStyleName(HairStyles.DefaultFacialHairStyle);
        }

        // Grown up for anything that may be asked of a maid.
        var age = _random.Next(WorkerAgeFrom, WorkerAgeTo);
        if (_proto.TryIndex<SpeciesPrototype>(profile.Species, out var species))
            age = Math.Max(age, species.MinAge);
        return profile.WithAge(age);
    }

    private bool CanBeWoman(string species)
    {
        return _proto.TryIndex<SpeciesPrototype>(species, out var proto) && proto.Sexes.Contains(Sex.Female);
    }
}
