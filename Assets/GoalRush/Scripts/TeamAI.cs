using System.Collections.Generic;
using UnityEngine;

// Attach to an empty GameObject on EACH team (BlueTeam and RedTeam).
// - On the Red team it drives all five players.
// - On the Blue team it drives the four teammates you are NOT controlling
//   (it automatically skips whichever player has IsControlled = true).
//
// v3: this is now ONE team brain instead of ten independent players. Every 0.2 s it looks
// at who has the ball and hands out ROLES. Each player then reacts to their new role after
// their own short reaction delay, so the team shifts like a unit instead of all at once.
//
//   WE HAVE THE BALL    carrier dribbles / passes / shoots; Attacker, SupportHigh and
//                       SupportLow make runs into open space around the carrier.
//   THEY HAVE THE BALL  Presser closes the carrier down and tackles; Cover sits goal-side
//                       behind the presser; LaneBlock players stand in the passing lanes
//                       of the other opponents; the rest hold shape.
//   LOOSE BALL          nearest player chases it; everyone else holds shape.
//
// Roles come from array order: elements 0-3 are outfield (0 = forward, 1 and 2 = wide
// midfielders, 3 = defender) and "Goalkeeper Index" (default 4) is the keeper.
// A player's home spot is simply where you placed them in the scene (their kickoff position).
public class TeamAI : MonoBehaviour
{
    private enum Role { Hold, Attacker, SupportHigh, SupportLow, Chaser, Presser, Cover, LaneBlock }

    [Header("Team")]
    [SerializeField] private TeamSide side = TeamSide.Red;
    [SerializeField] private PlayerMovement[] players = new PlayerMovement[5];
    [SerializeField] private PlayerMovement[] opponents = new PlayerMovement[5];
    [SerializeField] private SoccerBall ball;
    [SerializeField] private int goalkeeperIndex = 4;

    [Header("Pitch")]
    [Tooltip("Distance from the center spot to each goal line.")]
    [SerializeField] private float goalLineX = 9f;

    [Header("Speed (lower = easier)")]
    [SerializeField, Range(0.4f, 1f)] private float chaseSpeed = 0.9f;
    [SerializeField, Range(0.4f, 1f)] private float supportSpeed = 0.75f;
    [SerializeField, Range(0.4f, 1f)] private float keeperSpeed = 0.9f;

    [Header("Attacking")]
    [SerializeField] private float shootRange = 6f;
    [SerializeField] private float shootAimSpread = 0.9f;
    [Tooltip("The carrier waits this long after getting the ball before passing or shooting.")]
    [SerializeField] private float minHoldBeforeKick = 0.35f;
    [SerializeField] private float kickCooldown = 0.5f;
    [Tooltip("An opponent this close counts as pressuring the carrier.")]
    [SerializeField] private float pressureRadius = 1.5f;
    [Tooltip("A pass needs this much space between its line and every opponent.")]
    [SerializeField] private float passLaneClearance = 1.2f;
    [Tooltip("After this long on the ball the carrier looks for a pass even without pressure.")]
    [SerializeField] private float maxDribbleSeconds = 3f;

    [Header("Defending")]
    [Tooltip("The presser tries a tackle inside this distance of the carrier.")]
    [SerializeField] private float tackleTryRange = 1.15f;
    [Tooltip("Chance to attempt a tackle each time the presser checks (0 = never, 1 = always).")]
    [SerializeField, Range(0f, 1f)] private float tackleAggression = 0.5f;
    [SerializeField] private float tackleCheckInterval = 0.3f;

    [Header("Coordination")]
    [SerializeField] private float thinkInterval = 0.2f;
    [Tooltip("Each player reacts to a new role after a random delay in this range (seconds).")]
    [SerializeField] private float reactionMin = 0.05f;
    [SerializeField] private float reactionMax = 0.35f;
    [Tooltip("Keep the current chaser/presser unless someone is this much closer.")]
    [SerializeField] private float switchMargin = 0.8f;
    [Tooltip("Teammates push away from each other inside this distance.")]
    [SerializeField] private float spacing = 1.6f;

    [Header("Goalkeeper")]
    [Tooltip("Fastest ball the AI keeper can catch (outfield players use 9).")]
    [SerializeField] private float keeperControlSpeed = 14f;
    [SerializeField] private float keeperHoldSeconds = 0.8f;

    [Header("Passing")]
    [Tooltip("Chance, each time the carrier looks around (about every 0.4 s), to pass to a clearly better-placed teammate even when not pressured.")]
    [SerializeField, Range(0f, 1f)] private float passEagerness = 0.55f;
    [Tooltip("The teammate must be at least this much further upfield, and this open, to be worth a pass when not pressured.")]
    [SerializeField] private float passMinGain = 1f;
    [SerializeField] private float passMinSpace = 2f;

    [Header("Team shape (compact formation)")]
    [Tooltip("How much the whole team slides up and down the pitch with the ball (0 = never, 1 = fully).")]
    [SerializeField, Range(0f, 1f)] private float blockFollowsBall = 0.5f;
    [Tooltip("1 = keep the home spacing between defenders and attackers, lower = squeeze the lines together.")]
    [SerializeField, Range(0.4f, 1f)] private float lineSqueeze = 0.8f;
    [Tooltip("1 = keep the home width, lower = narrower and more compact.")]
    [SerializeField, Range(0.4f, 1f)] private float widthSqueeze = 0.75f;
    [Tooltip("How quickly the idle players' targets slide (higher = snappier, lower = calmer).")]
    [SerializeField] private float shapeSmoothing = 4f;

    private float attackDirection;     // +1 = attacks toward +X, -1 = toward -X
    private float nextPassLook;
    private float homeCenterDepth;     // average depth of the outfield players' kickoff spots
    private Vector2[] holdTarget;
    private bool[] holdTargetReady;
    private DifficultyProfile profile;
    private Vector2 opponentGoal;
    private Vector2 ownGoal;
    private float nextKickTime;
    private float nextThinkTime;
    private int currentChaser = -1;
    private int currentPresser = -1;

    private Role[] roles;
    private Role[] pendingRoles;
    private float[] applyAt;
    private float[] reaction;
    private float[] nextTackleCheck;
    private int[] markIndex;
    private float[] playerDistance;
    private float[] opponentDistance;

    private readonly List<int> sorted = new List<int>();
    private readonly List<int> remaining = new List<int>();
    private readonly List<int> threats = new List<int>();

    private void Start()
    {
        if (ball == null || players == null || players.Length == 0 || opponents == null)
        {
            Debug.LogError("TeamAI: assign the Ball, Players and Opponents in the Inspector.", this);
            enabled = false;
            return;
        }

        attackDirection = side == TeamSide.Blue ? 1f : -1f;

        // Difficulty only changes the opponent (Red). Your own AI teammates always play on Normal.
        profile = side == TeamSide.Red ? GameSettings.Profile : GameSettings.NormalProfile;
        tackleAggression = Mathf.Clamp01(tackleAggression * profile.aggression);
        chaseSpeed = Mathf.Clamp(chaseSpeed * profile.aiSpeed, 0.2f, 1.2f);
        supportSpeed = Mathf.Clamp(supportSpeed * profile.aiSpeed, 0.2f, 1.2f);
        keeperSpeed = Mathf.Clamp(keeperSpeed * profile.keeperSpeed, 0.2f, 1.2f);
        keeperControlSpeed *= profile.keeperControl;
        shootAimSpread *= profile.aimSpreadScale;
        reactionMin *= profile.reactionScale;
        reactionMax *= profile.reactionScale;

        opponentGoal = new Vector2(attackDirection * goalLineX, 0f);
        ownGoal = new Vector2(-attackDirection * goalLineX, 0f);

        int count = players.Length;
        roles = new Role[count];
        pendingRoles = new Role[count];
        applyAt = new float[count];
        reaction = new float[count];
        nextTackleCheck = new float[count];
        markIndex = new int[count];
        playerDistance = new float[count];
        opponentDistance = new float[opponents != null ? opponents.Length : 0];

        holdTarget = new Vector2[count];
        holdTargetReady = new bool[count];

        float depthSum = 0f;
        int outfield = 0;
        for (int i = 0; i < count; i++)
        {
            if (i != goalkeeperIndex && players[i] != null)
            {
                depthSum += players[i].StartPosition.x * attackDirection;
                outfield++;
            }
        }

        homeCenterDepth = outfield > 0 ? depthSum / outfield : 0f;

        for (int i = 0; i < count; i++)
        {
            reaction[i] = Random.Range(reactionMin, reactionMax);
            markIndex[i] = -1;

            if (players[i] != null)
            {
                players[i].SetSide(side);
            }
        }

        if (goalkeeperIndex >= 0 && goalkeeperIndex < count && players[goalkeeperIndex] != null)
        {
            players[goalkeeperIndex].SetControlSpeed(keeperControlSpeed);
            players[goalkeeperIndex].SetGoalkeeper(true);
        }
    }

    private void Update()
    {
        // Idle during countdowns, goal celebrations, pause and results.
        if (!MatchManager.InputAllowed)
        {
            return;
        }

        if (Time.time >= nextThinkTime)
        {
            nextThinkTime = Time.time + thinkInterval;
            Think();
        }

        for (int i = 0; i < players.Length; i++)
        {
            if (roles[i] != pendingRoles[i] && Time.time >= applyAt[i])
            {
                roles[i] = pendingRoles[i];
            }
        }

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player == null || player.IsControlled)
            {
                continue;
            }

            bool hasBall = ball.Holder == player;

            if (i == goalkeeperIndex)
            {
                if (hasBall) RunKeeperWithBall(player);
                else RunKeeper(player);
            }
            else if (hasBall)
            {
                RunCarrier(player);
            }
            else
            {
                RunRole(i, player);
            }
        }
    }

    // =====================================================================
    //  TEAM THINKING: who does what right now
    // =====================================================================

    private void Think()
    {
        PlayerMovement holder = ball.Holder;

        if (holder != null && holder.Side == side)
        {
            AssignAttack(holder);
        }
        else if (holder != null && holder.IsGoalkeeper)
        {
            // Their keeper has the ball: we can't enter his box or tackle him, so keep our shape.
            AssignHoldAll();
        }
        else if (holder != null)
        {
            AssignDefend(holder);
        }
        else
        {
            AssignLoose();
        }
    }

    // A role only changes after that player's own reaction delay.
    private void QueueRole(int index, Role role)
    {
        if (pendingRoles[index] != role)
        {
            pendingRoles[index] = role;
            applyAt[index] = Time.time + reaction[index];
        }
    }

    private void AssignAttack(PlayerMovement holder)
    {
        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player == null || i == goalkeeperIndex || player.IsControlled || player == holder)
            {
                continue;
            }

            switch (i)
            {
                case 0: QueueRole(i, Role.Attacker); break;
                case 1: QueueRole(i, Role.SupportHigh); break;
                case 2: QueueRole(i, Role.SupportLow); break;
                default: QueueRole(i, Role.Hold); break;
            }
        }
    }

    private void AssignHoldAll()
    {
        currentPresser = -1;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player == null || i == goalkeeperIndex || player.IsControlled)
            {
                continue;
            }

            QueueRole(i, Role.Hold);
        }
    }

    private void AssignLoose()
    {
        Vector2 predicted = ball.Position + ball.Velocity * 0.5f;
        BuildSortedOutfield(predicted, true);

        int chaser = -1;
        if (sorted.Count > 0)
        {
            chaser = KeepIfClose(sorted[0], currentChaser);

            // If a human-controlled player is nearer, let the human go for it.
            if (HumanDistance(predicted) < playerDistance[chaser])
            {
                chaser = -1;
            }
        }

        currentChaser = chaser;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player == null || i == goalkeeperIndex || player.IsControlled)
            {
                continue;
            }

            QueueRole(i, i == chaser ? Role.Chaser : Role.Hold);
        }
    }

    private void AssignDefend(PlayerMovement holder)
    {
        Vector2 carrier = holder.Position;
        BuildSortedOutfield(carrier, false);

        // 1) Presser: nearest AI player, unless a human-controlled player is closer
        //    (then the human is the one pressing).
        int presser = -1;
        if (sorted.Count > 0)
        {
            presser = KeepIfClose(sorted[0], currentPresser);

            if (HumanDistance(carrier) <= playerDistance[presser])
            {
                presser = -1;
            }
        }

        currentPresser = presser;

        remaining.Clear();
        foreach (int index in sorted)
        {
            if (index != presser)
            {
                remaining.Add(index);
            }
        }

        // 2) Cover: next nearest, stands goal-side behind the presser.
        int cover = -1;
        if (remaining.Count > 0)
        {
            cover = remaining[0];
            remaining.RemoveAt(0);
        }

        // 3) Lane blockers: opponents sorted by how close they are to OUR goal;
        //    the most dangerous ones each get the nearest free defender.
        threats.Clear();
        for (int j = 0; j < opponents.Length; j++)
        {
            PlayerMovement opponent = opponents[j];
            if (opponent == null || j == goalkeeperIndex || opponent == holder)
            {
                continue;
            }

            opponentDistance[j] = Vector2.Distance(opponent.Position, ownGoal);
            threats.Add(j);
        }

        threats.Sort((a, b) => opponentDistance[a].CompareTo(opponentDistance[b]));

        foreach (int threat in threats)
        {
            if (remaining.Count == 0)
            {
                break;
            }

            Vector2 target = opponents[threat].Position;
            int nearest = remaining[0];
            float nearestDistance = float.MaxValue;

            foreach (int candidate in remaining)
            {
                float distance = Vector2.Distance(players[candidate].Position, target);
                if (distance < nearestDistance)
                {
                    nearestDistance = distance;
                    nearest = candidate;
                }
            }

            markIndex[nearest] = threat;
            QueueRole(nearest, Role.LaneBlock);
            remaining.Remove(nearest);
        }

        // 4) Anyone left holds shape.
        foreach (int index in remaining)
        {
            QueueRole(index, Role.Hold);
        }

        if (presser >= 0) QueueRole(presser, Role.Presser);
        if (cover >= 0) QueueRole(cover, Role.Cover);
    }

    // Non-keeper, non-human players sorted nearest-first to 'reference'.
    private void BuildSortedOutfield(Vector2 reference, bool mustBeAbleToPickUp)
    {
        sorted.Clear();

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player == null || i == goalkeeperIndex || player.IsControlled)
            {
                continue;
            }

            if (mustBeAbleToPickUp && Time.time < player.NoPickupUntil)
            {
                continue;
            }

            playerDistance[i] = Vector2.Distance(player.Position, reference);
            sorted.Add(i);
        }

        sorted.Sort((a, b) => playerDistance[a].CompareTo(playerDistance[b]));
    }

    // Stops two almost-equally-close players from swapping jobs every think.
    private int KeepIfClose(int best, int current)
    {
        if (current >= 0 && current != best && sorted.Contains(current) &&
            playerDistance[current] <= playerDistance[best] + switchMargin)
        {
            return current;
        }

        return best;
    }

    private float HumanDistance(Vector2 reference)
    {
        float best = float.MaxValue;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement player = players[i];
            if (player != null && i != goalkeeperIndex && player.IsControlled)
            {
                best = Mathf.Min(best, Vector2.Distance(player.Position, reference));
            }
        }

        return best;
    }

    // =====================================================================
    //  RUNNING A ROLE (every frame)
    // =====================================================================

    private void RunRole(int index, PlayerMovement player)
    {
        PlayerMovement holder = ball.Holder;
        bool weHaveBall = holder != null && holder.Side == side;
        bool theyHaveBall = holder != null && !weHaveBall;

        Role role = roles[index];

        // A role only makes sense for the matching phase. If the ball changed hands
        // since the last think, fall back to holding shape until the next one.
        switch (role)
        {
            case Role.Presser:
            case Role.Cover:
            case Role.LaneBlock:
                if (!theyHaveBall) role = Role.Hold;
                break;
            case Role.Attacker:
            case Role.SupportHigh:
            case Role.SupportLow:
                if (!weHaveBall) role = Role.Hold;
                break;
            case Role.Chaser:
                if (holder != null) role = Role.Hold;
                break;
        }

        switch (role)
        {
            case Role.Presser: RunPresser(index, player, holder); break;
            case Role.Cover: RunCover(index, player, holder); break;
            case Role.LaneBlock: RunLaneBlock(index, player, holder); break;
            case Role.Attacker: RunAttacker(index, player, holder); break;
            case Role.SupportHigh: RunSupport(index, player, holder, 3f); break;
            case Role.SupportLow: RunSupport(index, player, holder, -3f); break;
            case Role.Chaser: RunChaser(player); break;
            default: RunHold(index, player); break;
        }
    }

    // ---- Defending ------------------------------------------------------

    // Close the carrier down from the goal side, then lunge when in range.
    private void RunPresser(int index, PlayerMovement player, PlayerMovement holder)
    {
        Vector2 position = player.Position;
        Vector2 carrier = holder.Position;
        Vector2 toOwnGoal = (ownGoal - carrier).normalized;

        float distance = Vector2.Distance(position, carrier);
        MoveToward(player, carrier + toOwnGoal * 0.8f, chaseSpeed, distance > 3f);

        TryAiTackle(index, player, carrier);
    }

    // Every tackleCheckInterval, if close enough and facing the carrier, roll against tackleAggression.
    private void TryAiTackle(int index, PlayerMovement player, Vector2 carrier)
    {
        Vector2 position = player.Position;
        float distance = Vector2.Distance(position, carrier);

        if (distance > tackleTryRange || Time.time < nextTackleCheck[index] || !player.CanTackle)
        {
            return;
        }

        nextTackleCheck[index] = Time.time + tackleCheckInterval;

        Vector2 toCarrier = (carrier - position).normalized;
        if (Vector2.Dot(player.FacingDirection, toCarrier) > 0.4f && Random.value < tackleAggression)
        {
            player.TryStartTackle(toCarrier);
        }
    }

    // Sit behind the presser (between the carrier and our goal) in case he is beaten.
    private void RunCover(int index, PlayerMovement player, PlayerMovement holder)
    {
        Vector2 carrier = holder.Position;
        Vector2 toOwnGoal = (ownGoal - carrier).normalized;

        Vector2 target = carrier + toOwnGoal * 2.4f;
        target = Separate(index, target);
        MoveToward(player, ClampToPitch(target), Mathf.Min(1f, supportSpeed * 1.15f), true);

        // On Hard the cover player also steps in for a tackle if the carrier gets close.
        if (profile.aggression > 1.3f)
        {
            TryAiTackle(index, player, carrier);
        }
    }

    // Stand on the passing lane between the carrier and the opponent we are marking.
    private void RunLaneBlock(int index, PlayerMovement player, PlayerMovement holder)
    {
        int mark = markIndex[index];
        if (mark < 0 || mark >= opponents.Length || opponents[mark] == null)
        {
            RunHold(index, player);
            return;
        }

        Vector2 carrier = holder.Position;
        Vector2 receiver = opponents[mark].Position;
        Vector2 toOwnGoal = (ownGoal - receiver).normalized;

        // 60% of the way to the receiver, nudged goal-side so we are also covering him.
        Vector2 target = Vector2.Lerp(carrier, receiver, 0.6f) + toOwnGoal * 0.3f;
        target = Separate(index, target);
        MoveToward(player, ClampToPitch(target), supportSpeed, true);
    }

    // ---- Attacking ------------------------------------------------------

    // Run into space near the enemy goal, on the opposite side of the pitch to the carrier.
    private void RunAttacker(int index, PlayerMovement player, PlayerMovement holder)
    {
        Vector2 carrier = holder.Position;

        float progress = Mathf.Clamp(carrier.x * attackDirection + 2.5f, 4.5f, 7.6f);
        float y = carrier.y >= 0f ? -1.8f : 1.8f;

        Vector2 target = new Vector2(attackDirection * progress, y);
        target = Separate(index, target);
        MoveToward(player, ClampToPitch(target), supportSpeed, true);
    }

    // Wide midfielders offer a passing angle level with or just ahead of the carrier.
    private void RunSupport(int index, PlayerMovement player, PlayerMovement holder, float width)
    {
        Vector2 carrier = holder.Position;

        float progress = Mathf.Clamp(carrier.x * attackDirection + 2f, -6.5f, 7f);
        Vector2 target = new Vector2(attackDirection * progress, width);
        target = Separate(index, target);
        MoveToward(player, ClampToPitch(target), supportSpeed, true);
    }

    // ---- Loose ball and default shape -----------------------------------

    private void RunChaser(PlayerMovement player)
    {
        Vector2 ballPosition = ball.Position;
        float distance = Vector2.Distance(player.Position, ballPosition);

        // Aim a little ahead of a rolling ball.
        float lookAhead = Mathf.Clamp(distance / 5f, 0f, 0.8f);
        Vector2 target = ballPosition + ball.Velocity * lookAhead;

        MoveToward(player, ClampToPitch(target), chaseSpeed, distance > 2.5f);
    }

    // Hold a compact team shape. The whole block slides up and down with the ball (lines stay
    // the same distance apart, just squeezed a little) and shifts sideways toward the ball.
    // Targets are smoothed so idle players glide instead of twitching.
    private void RunHold(int index, PlayerMovement player)
    {
        Vector2 home = player.StartPosition;
        Vector2 ballPosition = ball.Position;

        float ballDepth = ballPosition.x * attackDirection;
        float anchorDepth = Mathf.Clamp(ballDepth * blockFollowsBall - 1f, -4f, 3f);

        float homeDepth = home.x * attackDirection;
        float depth = anchorDepth + (homeDepth - homeCenterDepth) * lineSqueeze;
        depth = Mathf.Clamp(depth, -7.5f, 7.5f);

        float y = home.y * widthSqueeze + ballPosition.y * 0.3f;

        Vector2 raw = new Vector2(depth * attackDirection, y);

        if (!holdTargetReady[index])
        {
            holdTarget[index] = player.Position;
            holdTargetReady[index] = true;
        }

        float blend = 1f - Mathf.Exp(-shapeSmoothing * Time.deltaTime);
        holdTarget[index] = Vector2.Lerp(holdTarget[index], raw, blend);

        Vector2 target = Separate(index, holdTarget[index]);
        MoveToward(player, ClampToPitch(target), supportSpeed, false);
    }

    // =====================================================================
    //  THE BALL CARRIER
    // =====================================================================

    private void RunCarrier(PlayerMovement player)
    {
        Vector2 position = player.Position;
        float held = ball.HeldDuration;
        bool canKick = held >= minHoldBeforeKick && Time.time >= nextKickTime;

        // 1) In range of the goal: shoot at a random spot inside the goal mouth.
        if (canKick && Vector2.Distance(position, opponentGoal) <= shootRange)
        {
            Vector2 aimPoint = opponentGoal + new Vector2(0f, Random.Range(-shootAimSpread, shootAimSpread));
            Vector2 direction = aimPoint - position;

            if (Vector2.Dot(direction.normalized, new Vector2(attackDirection, 0f)) > 0.3f &&
                Kick(player, direction, true))
            {
                return;
            }
        }

        // 2) Under pressure, or held too long: pass to a free teammate (any direction is fine).
        bool pressured = IsPressured(position);
        if (canKick && (pressured || held > maxDribbleSeconds) &&
            TryFindPass(player, position, true, out Vector2 passTarget) &&
            KickPass(player, passTarget))
        {
            return;
        }

        // 2b) Not pressured: every so often look for a teammate who is clearly better placed
        //     (further upfield and in open space) and play it to them.
        if (canKick && Time.time >= nextPassLook)
        {
            nextPassLook = Time.time + 0.4f;

            if (Random.value < passEagerness &&
                TryFindPass(player, position, false, out Vector2 forwardTarget))
            {
                float gain = (forwardTarget.x - position.x) * attackDirection;
                float space = Mathf.Min(NearestOpponentDistance(forwardTarget), 3f);

                if (gain >= passMinGain && space >= passMinSpace && KickPass(player, forwardTarget))
                {
                    return;
                }
            }
        }

        // 3) Otherwise dribble toward goal, steering around opponents in the way.
        Vector2 toGoal = (opponentGoal - position).normalized;
        Vector2 steer = toGoal;
        Vector2 sideways = new Vector2(-toGoal.y, toGoal.x);
        float nearestOpponent = float.MaxValue;

        foreach (PlayerMovement opponent in opponents)
        {
            if (opponent == null)
            {
                continue;
            }

            Vector2 away = position - opponent.Position;
            float distance = away.magnitude;
            nearestOpponent = Mathf.Min(nearestOpponent, distance);

            // Only dodge opponents that are actually ahead of us.
            if (distance > 0.01f && distance < 2.4f && Vector2.Dot(-away.normalized, toGoal) > 0f)
            {
                float sign = Vector2.Dot(away, sideways) >= 0f ? 1f : -1f;
                steer += sideways * sign * (2.4f - distance) * 0.8f;
            }
        }

        // Challenged hard from close range: barge the defender away (the carrier's tackle).
        if (nearestOpponent < 0.9f && player.CanShoulderCharge &&
            Random.value < 0.06f * Mathf.Max(0.5f, profile.aggression))
        {
            player.TryShoulderCharge();
        }

        // Don't dribble along the touchline.
        if (Mathf.Abs(position.y) > 3.8f)
        {
            steer.y -= Mathf.Sign(position.y) * 0.5f;
        }

        player.SetMovement(steer.normalized * chaseSpeed, nearestOpponent > 3f);
    }

    // A pass aimed at a teammate's position (the ball works out how hard to hit it).
    private bool KickPass(PlayerMovement player, Vector2 targetPoint)
    {
        if (!ball.TryPass(player, targetPoint))
        {
            return false;
        }

        nextKickTime = Time.time + kickCooldown;
        return true;
    }

    private bool Kick(PlayerMovement player, Vector2 direction, bool shoot)
    {
        if (!ball.TryKick(player, direction, shoot))
        {
            return false;
        }

        nextKickTime = Time.time + kickCooldown;
        return true;
    }

    private bool IsPressured(Vector2 position)
    {
        foreach (PlayerMovement opponent in opponents)
        {
            if (opponent != null && Vector2.Distance(opponent.Position, position) < pressureRadius)
            {
                return true;
            }
        }

        return false;
    }

    // Best open teammate: ahead of us if possible, in space, with a clear passing lane.
    // 'relaxed' (used under pressure and by the keeper) accepts sideways and backward passes
    // and a tighter lane, so there is nearly always someone to pass to.
    private bool TryFindPass(PlayerMovement passer, Vector2 position, bool relaxed, out Vector2 target)
    {
        target = Vector2.zero;
        float bestScore = relaxed ? -3f : 0f;
        float laneNeeded = relaxed ? passLaneClearance * 0.6f : passLaneClearance;
        bool found = false;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement mate = players[i];
            if (mate == null || mate == passer || i == goalkeeperIndex)
            {
                continue;
            }

            // Pass to where they are going, not where they are.
            Vector2 point = mate.Position + mate.CurrentVelocity * 0.3f;
            point = ClampToPitch(point);

            Vector2 toMate = point - position;
            float distance = toMate.magnitude;
            if (distance < 1.8f || distance > 10f)
            {
                continue;
            }

            if (LaneClearance(position, point) < laneNeeded)
            {
                continue;
            }

            float space = Mathf.Min(NearestOpponentDistance(point), 3f);
            float progress = toMate.x * attackDirection;
            float score = progress * 0.6f + space * 0.8f - distance * 0.1f;

            if (score > bestScore)
            {
                bestScore = score;
                target = point;
                found = true;
            }
        }

        return found;
    }

    // Smallest distance from any opponent to the line of the pass.
    private float LaneClearance(Vector2 from, Vector2 to)
    {
        float best = float.MaxValue;

        foreach (PlayerMovement opponent in opponents)
        {
            if (opponent != null)
            {
                best = Mathf.Min(best, DistanceToSegment(opponent.Position, from, to));
            }
        }

        return best;
    }

    private float NearestOpponentDistance(Vector2 point)
    {
        float best = float.MaxValue;

        foreach (PlayerMovement opponent in opponents)
        {
            if (opponent != null)
            {
                best = Mathf.Min(best, Vector2.Distance(opponent.Position, point));
            }
        }

        return best;
    }

    private static float DistanceToSegment(Vector2 point, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(point - a, ab) / Mathf.Max(ab.sqrMagnitude, 0.0001f));
        return Vector2.Distance(point, a + ab * t);
    }

    // =====================================================================
    //  GOALKEEPER
    // =====================================================================

    private void RunKeeper(PlayerMovement keeper)
    {
        Vector2 ballPosition = ball.Position;
        float distanceToBall = Vector2.Distance(keeper.Position, ballPosition);

        bool ballIsLoose = ball.Holder == null;
        bool ballInBox = Mathf.Abs(ballPosition.x - ownGoal.x) < 3.5f && Mathf.Abs(ballPosition.y) < 2.8f;

        // Loose ball in the box and close: come off the line and claim it.
        if (ballIsLoose && ballInBox && distanceToBall < 3.5f)
        {
            MoveToward(keeper, ballPosition + ball.Velocity * 0.3f, keeperSpeed, true);
            return;
        }

        // Otherwise stay on an arc in front of goal, on the line between goal and ball.
        Vector2 toBall = ballPosition - ownGoal;
        float radius = Mathf.Clamp(toBall.magnitude * 0.18f, 1.2f, 2.6f);
        Vector2 target = ownGoal + toBall.normalized * radius;
        target.y = Mathf.Clamp(target.y, -2f, 2f);

        // Shot incoming? Read where it will cross the goal line and go there.
        // How well the keeper reads it depends on the difficulty.
        Vector2 velocity = ball.Velocity;
        float towardGoal = velocity.x * Mathf.Sign(ownGoal.x);
        bool shotComing = ballIsLoose && towardGoal > 3f;

        if (shotComing && profile.keeperAnticipation > 0f)
        {
            float time = (ownGoal.x - ballPosition.x) / velocity.x;
            float predictedY = Mathf.Clamp(ballPosition.y + velocity.y * time, -2f, 2f);
            target.y = Mathf.Lerp(target.y, predictedY, profile.keeperAnticipation);
            target.x = Mathf.Lerp(target.x, ownGoal.x - Mathf.Sign(ownGoal.x) * 0.9f, profile.keeperAnticipation * 0.5f);
        }

        float speed = shotComing ? Mathf.Min(1.2f, keeperSpeed * 1.15f) : keeperSpeed;
        MoveToward(keeper, target, speed, shotComing);
    }

    // Keeper has the ball: pause, then pass to a free teammate or clear it upfield.
    private void RunKeeperWithBall(PlayerMovement keeper)
    {
        // Barely move, but turn to face upfield while holding the ball, so the carried ball
        // swings round to the front of him (not between him and his own goal).
        keeper.SetMovement(new Vector2(attackDirection, 0f) * 0.05f, false);

        if (ball.HeldDuration < keeperHoldSeconds || Time.time < nextKickTime)
        {
            return;
        }

        if (TryFindPass(keeper, keeper.Position, true, out Vector2 passTarget) && KickPass(keeper, passTarget))
        {
            return;
        }

        Vector2 clearDirection = new Vector2(attackDirection, Random.Range(-0.6f, 0.6f));
        Kick(keeper, clearDirection, true);
    }

    // =====================================================================
    //  MOVEMENT HELPERS
    // =====================================================================

    // Walk to a target and ease off as we arrive, instead of stopping dead.
    private static void MoveToward(PlayerMovement player, Vector2 target, float speedScale, bool sprintWhenFar)
    {
        Vector2 delta = target - player.Position;
        float distance = delta.magnitude;

        if (distance < 0.2f)
        {
            player.SetMovement(Vector2.zero, false);
            return;
        }

        float arrive = Mathf.Max(Mathf.Clamp01(distance / 1f), 0.25f);
        player.SetMovement(delta / distance * (speedScale * arrive), sprintWhenFar && distance > 2.5f);
    }

    // Push a target away from teammates who are too close, so players don't bunch up.
    private Vector2 Separate(int index, Vector2 target)
    {
        for (int j = 0; j < players.Length; j++)
        {
            if (j == index || players[j] == null)
            {
                continue;
            }

            Vector2 away = target - players[j].Position;
            float distance = away.magnitude;

            if (distance > 0.01f && distance < spacing)
            {
                target += away.normalized * ((spacing - distance) * 0.6f);
            }
        }

        return target;
    }

    private static Vector2 ClampToPitch(Vector2 point)
    {
        return new Vector2(Mathf.Clamp(point.x, -8.4f, 8.4f), Mathf.Clamp(point.y, -4.4f, 4.4f));
    }
}
