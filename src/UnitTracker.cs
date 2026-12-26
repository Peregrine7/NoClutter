using System.Collections.Generic;
using UnityEngine;

namespace HudDeclutter;

internal sealed class UnitState
{
    public Look Look;
    public float Alpha = -1f;
    public UnitFacts Facts;
    public bool CrowdCandidate, CanvasResized;
    public float NextEvaluation, NextLockedCheck, LastSeen, WeaponRange, NextRangeCheck;
    /// <summary>Which way a missile pointed when last seen; zero if not known.</summary>
    public Vector3 Heading;
    public int TerrainStreak, FadeFrame = -1;

    /// <summary>Alpha including any pulse; Alpha itself stays the plain fade so hiding is unaffected.</summary>
    public float DrawAlpha => DeclutterRules.Pulses(Plugin.Pulse.Value, Look)
        ? Alpha * DeclutterRules.Pulse(Time.time, Plugin.PulseSpeed.Value, Plugin.PulseDepth.Value)
        : Alpha;

    public bool Hidden => Look.Hidden && Alpha <= 0.01f;
}

/// <summary>
/// Works out how each unit's icon should look. Shared by both HUD styles. Facts are refreshed about
/// five times a second per unit, staggered, with a cap on terrain raycasts per frame: a large
/// mission has around 2,000 units.
/// </summary>
internal static class UnitTracker
{
    private const float Interval = 0.2f, CrowdInterval = 0.5f, LockMemory = 4f;
    private const int MaxRaycastsPerFrame = 40;

    private static readonly Dictionary<uint, UnitState> States = new Dictionary<uint, UnitState>();
    private static readonly Dictionary<uint, float> RadarLocks = new Dictionary<uint, float>();
    private static readonly List<float> Distances = new List<float>();
    private static readonly List<uint> Expired = new List<uint>();
    private static Aircraft _aircraft;
    private static int _raycastFrame, _raycasts;
    private static float _nextCrowdCheck, _crowdCutoff = float.PositiveInfinity;

    internal static void Reset(Aircraft aircraft)
    {
        // ReferenceEquals: a destroyed aircraft compares equal to null but still holds the handler.
        if (!ReferenceEquals(_aircraft, null)) _aircraft.onRadarWarning -= OnRadarWarning;
        _aircraft = aircraft;
        if (aircraft != null) aircraft.onRadarWarning += OnRadarWarning;
        States.Clear();
        RadarLocks.Clear();
        _crowdCutoff = float.PositiveInfinity;
        _nextCrowdCheck = 0f;
    }

    private static void OnRadarWarning(Aircraft.OnRadarWarning warning)
    {
        if (warning.isTarget && warning.emitter != null)
            RadarLocks[warning.emitter.persistentID.Id] = Time.unscaledTime;
    }

    internal static UnitState Get(Unit unit) =>
        unit != null && States.TryGetValue(unit.persistentID.Id, out UnitState state) ? state : null;

    /// <param name="selected">Locked by the player.</param>
    /// <param name="flashing">Highlighted by the game.</param>
    internal static UnitState Update(Unit unit, Aircraft aircraft, bool selected, bool flashing, bool gameMinimized, float contactAge)
    {
        if (!ReferenceEquals(aircraft, _aircraft)) Reset(aircraft);
        float now = Time.unscaledTime;
        if (now >= _nextCrowdCheck) UpdateCrowding(now);

        uint id = unit.persistentID.Id;
        if (!States.TryGetValue(id, out UnitState state)) States[id] = state = new UnitState();
        state.LastSeen = now;

        if (Plugin.Peeking || selected || flashing || contactAge < Plugin.NewContactSeconds.Value || DemandsAttention(unit, id, now))
        {
            // Straight to full: something demanding attention should not fade in.
            state.Look = new Look { Cut = !Plugin.Peeking && (selected || IsIncomingMissile(unit, aircraft)) && IsLockedBlocked(unit, aircraft, state, now) };
            state.Alpha = 1f;
            state.CrowdCandidate = false;
            state.NextEvaluation = 0f;
            return state;
        }

        if (now >= state.NextEvaluation)
        {
            state.NextEvaluation = now + Interval * (0.85f + id % 31 * 0.01f);
            Evaluate(unit, aircraft, state, gameMinimized, now);
        }
        Fade(state);
        return state;
    }

    /// <summary>
    /// A missile aimed at the player, which the game flashes yellow. No setting may alter these.
    /// Only ones the warning system has detected, so this reveals nothing the game does not.
    /// </summary>
    internal static bool IsIncomingMissile(Unit unit, Aircraft aircraft)
    {
        if (!(unit is Missile missile) || aircraft == null) return false;
        MissileWarning warning = aircraft.GetMissileWarningSystem();
        return warning != null && warning.knownMissiles.Contains(missile);
    }

    /// <summary>A missile, bomb or rocket fired by the player's current aircraft, while the option to keep those clear is on.</summary>
    internal static bool IsOwnMissile(Unit unit, Aircraft aircraft) =>
        Plugin.OwnMissilesFull.Value && unit is Missile missile && aircraft is not null && missile.ownerID == aircraft.persistentID;

    /// <summary>Missiles shown in full whatever the rules say, and with the landing gear down.</summary>
    internal static bool IsAlwaysShown(Unit unit, Aircraft aircraft) =>
        IsIncomingMissile(unit, aircraft) || IsOwnMissile(unit, aircraft);

    private static bool DemandsAttention(Unit unit, uint id, float now)
    {
        if (unit is Missile) return IsAlwaysShown(unit, _aircraft);
        return RadarLocks.TryGetValue(id, out float time) && now - time < LockMemory;
    }

    /// <summary>Whether something locked is behind terrain. It skips the other rules, so this is checked on its own.</summary>
    private static bool IsLockedBlocked(Unit unit, Aircraft aircraft, UnitState state, float now)
    {
        if (Plugin.LockedCutSize.Value <= 0f || Plugin.ActiveRules.TerrainBlocked == TerrainEffect.Normal) return false;
        FactionHQ hq = aircraft.NetworkHQ;
        if (hq == null || !hq.TryGetKnownPosition(unit, out GlobalPosition known)) return false;
        if (now >= state.NextLockedCheck)
        {
            state.NextLockedCheck = now + Interval;
            state.Facts.Distance = (known - aircraft.GlobalPosition()).magnitude; // The 3D HUD sizes the cuts by it.
            UpdateTerrain(unit, aircraft, known, state, ref state.Facts);
        }
        return state.Facts.TerrainBlocked;
    }

    private static void Evaluate(Unit unit, Aircraft aircraft, UnitState state, bool gameMinimized, float now)
    {
        FactionHQ hq = aircraft.NetworkHQ;
        CameraStateManager cam = SceneSingleton<CameraStateManager>.i;
        // Everything is judged from the position the player's side knows, never the true one.
        if (hq == null || cam == null || !hq.TryGetKnownPosition(unit, out GlobalPosition known))
        {
            state.Look = default;
            state.CrowdCandidate = false;
            return;
        }

        RuleSet rules = Plugin.ActiveRules;
        Limits limits = Plugin.ActiveLimits;
        UnitFacts u = state.Facts;
        u.Side = unit.NetworkHQ == null ? Side.Neutral : unit.NetworkHQ == hq ? Side.Friendly : Side.Enemy;
        u.Kind = unit is Aircraft ? Kind.Aircraft : unit is Missile ? Kind.Missile : unit is Building || unit is Scenery ? Kind.Building : Kind.Surface;
        u.Distance = (known - aircraft.GlobalPosition()).magnitude;
        u.Bands = DeclutterRules.BandsFor(u, limits);
        u.ViewAngle = Vector3.Angle(cam.transform.forward, known - cam.transform.GlobalPosition());
        u.GameMinimized = gameMinimized;
        u.Threat = u.Side == Side.Enemy && IsThreat(unit, aircraft, u, state, now);
        u.UnknownPosition = IsUnknown(unit, hq);
        u.WrongWeapon = u.Side == Side.Enemy && rules[Rule.WrongWeapon] != ShrinkEffect.Normal && IsWrongWeapon(unit);
        u.Crowded = false;
        bool filtered = DeclutterRules.IsFilteredMissile(u, limits);
        u.HeadingAtPlayer = filtered && IsHeadingAtPlayer(unit, hq, aircraft.GlobalPosition() - known, state);
        // A missile's terrain check also decides whether it is a threat, so it is needed even if terrain changes nothing else.
        if (rules.TerrainBlocked == TerrainEffect.Normal && !filtered) u.TerrainBlocked = false;
        else
        {
            // Something hidden for another reason does not need a raycast.
            UnitFacts clear = u;
            clear.TerrainBlocked = false;
            if (!DeclutterRules.Decide(clear, rules, limits).Hidden) UpdateTerrain(unit, aircraft, known, state, ref u);
        }

        Look look = DeclutterRules.Decide(u, rules, limits);
        state.CrowdCandidate = !DeclutterRules.IsThreat(u, limits) && !look.Hidden && u.ViewAngle < HalfDiagonalFov(cam.mainCamera);
        u.Crowded = state.CrowdCandidate && u.Distance > _crowdCutoff;
        state.Facts = u;
        state.Look = u.Crowded ? DeclutterRules.Decide(u, rules, limits) : look;
    }

    private static bool IsHeadingAtPlayer(Unit unit, FactionHQ hq, Vector3 toPlayer, UnitState state)
    {
        // Like the map's icons, only follow its heading while someone can see it.
        TrackingInfo tracking = hq.GetTrackingData(unit.persistentID);
        if (tracking == null || tracking.Observed()) state.Heading = unit.transform.forward;
        // Never seen pointing anywhere: assume the worst.
        return state.Heading == Vector3.zero
            || DeclutterRules.IsHeadingAt(Vector3.Angle(state.Heading, toPlayer), Plugin.ApproachAngle.Value, state.Facts.HeadingAtPlayer);
    }

    private static bool IsThreat(Unit unit, Aircraft aircraft, in UnitFacts u, UnitState state, float now)
    {
        if (u.Kind == Kind.Missile) return true;
        if (aircraft.definition.ThreatPosedBy(unit.definition.roleIdentity) <= 0f) return false;
        if (now >= state.NextRangeCheck)
        {
            state.NextRangeCheck = now + 5f;
            state.WeaponRange = AntiAirRange(unit);
        }
        return u.Distance <= state.WeaponRange * Plugin.ThreatRangeMultiplier.Value;
    }

    private static float AntiAirRange(Unit unit)
    {
        float range = 0f;
        foreach (WeaponStation station in unit.weaponStations)
        {
            WeaponInfo info = station?.WeaponInfo;
            if (info != null && info.effectiveness.antiAir > 0f)
                range = Mathf.Max(range, info.targetRequirements.maxRange);
        }
        return range;
    }

    internal static bool IsUnknown(Unit unit, FactionHQ hq)
    {
        if (hq.IsTargetPositionAccurate(unit, 20f)) return false;
        TrackingInfo tracking = hq.GetTrackingData(unit.persistentID);
        return tracking == null || Time.timeSinceLevelLoad - tracking.lastSpottedTime > Plugin.UnknownAfterSeconds.Value;
    }

    private static bool IsWrongWeapon(Unit unit)
    {
        WeaponInfo info = SceneSingleton<CombatHUD>.i.GetWeaponStation()?.WeaponInfo;
        if (info == null) return false;
        RoleIdentity e = info.effectiveness;
        // Fuel tanks, cargo and the like are effective against nothing; they should not dim everything.
        if (e.antiAir <= 0f && e.antiSurface <= 0f && e.antiMissile <= 0f && e.antiRadar <= 0f) return false;
        return unit.definition.GetOpportunity(e) <= 0f;
    }

    private static void UpdateTerrain(Unit unit, Aircraft aircraft, GlobalPosition known, UnitState state, ref UnitFacts u)
    {
        if (_raycastFrame != Time.frameCount) { _raycastFrame = Time.frameCount; _raycasts = 0; }
        if (_raycasts >= MaxRaycastsPerFrame)
        {
            state.NextEvaluation = 0f; // Over budget: keep the old answer and try again next frame.
            return;
        }
        _raycasts++;

        // Same layer and hit tolerance as the game's own Unit.LineOfSight, but to the known position.
        Vector3 target = known.ToLocalPosition() + Vector3.up * 2f;
        bool blocked = Physics.Linecast(aircraft.transform.position, target, out RaycastHit hit, PhysicsLayers.StaticsMask)
                       && (hit.point - target).magnitude > unit.maxRadius * 2f + 5f;
        // Two matching results in a row before changing, or icons flicker along ridge lines.
        state.TerrainStreak = blocked == u.TerrainBlocked ? 0 : state.TerrainStreak + 1;
        if (state.TerrainStreak < 2) return;
        u.TerrainBlocked = blocked;
        state.TerrainStreak = 0;
    }

    private static float HalfDiagonalFov(Camera camera)
    {
        if (camera == null) return 90f;
        float y = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad), x = y * camera.aspect;
        return Mathf.Atan(Mathf.Sqrt(x * x + y * y)) * Mathf.Rad2Deg;
    }

    private static void UpdateCrowding(float now)
    {
        _nextCrowdCheck = now + CrowdInterval;
        Distances.Clear();
        Expired.Clear();
        foreach (KeyValuePair<uint, UnitState> pair in States)
        {
            float age = now - pair.Value.LastSeen;
            if (age > 60f) Expired.Add(pair.Key);
            else if (age < CrowdInterval && pair.Value.CrowdCandidate) Distances.Add(pair.Value.Facts.Distance);
        }
        foreach (uint id in Expired) States.Remove(id);

        int max = Plugin.MaxIcons.Value;
        if (max <= 0 || Distances.Count <= max || Plugin.ActiveRules[Rule.Crowded] == ShrinkEffect.Normal)
        {
            _crowdCutoff = float.PositiveInfinity;
            return;
        }
        Distances.Sort();
        _crowdCutoff = Distances[max - 1];
    }

    private static void Fade(UnitState state)
    {
        if (state.FadeFrame == Time.frameCount) return;
        state.FadeFrame = Time.frameCount;
        float target = state.Look.Hidden ? 0f
            : Plugin.OpacityOf(state.Look.Dim) * (state.Look.IsPixel ? Plugin.PixelOpacity.Value : 1f);
        float seconds = Plugin.FadeSeconds.Value;
        state.Alpha = state.Alpha < 0f || seconds <= 0f
            ? target
            : Mathf.MoveTowards(state.Alpha, target, Time.unscaledDeltaTime / seconds);
    }
}
