using System.Collections.Generic;
using UnityEngine;

// Attach this to the root of each player prefab (both teams).
// Unity 6: use a Kinematic Rigidbody2D and a CircleCollider2D.
//
// v4 adds: a shoulder charge for the ball carrier, knockback, and a "run back to your kickoff
// spot" mode that MatchManager uses after every goal.
// v3 adds: smooth acceleration and turning, a tackle lunge (with recovery + cooldown),
// stun after losing a tackle, a team Side, and a static list of all players so the
// ball can find who is close enough to pick it up.
[RequireComponent(typeof(Rigidbody2D))]
public class PlayerMovement : MonoBehaviour
{
    // Every active player in the scene (both teams).
    public static readonly List<PlayerMovement> All = new List<PlayerMovement>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        All.Clear();
    }

    [Header("Movement")]
    [SerializeField] private float walkSpeed = 4f;
    [SerializeField] private float sprintMultiplier = 1.5f;
    [SerializeField] private float acceleration = 22f;
    [SerializeField] private float deceleration = 30f;
    [Tooltip("Degrees per second the body can turn. Also swings the ball around the feet.")]
    [SerializeField] private float turnSpeedDegrees = 720f;
    [Tooltip("Speed multiplier while this player is carrying the ball.")]
    [SerializeField, Range(0.5f, 1f)] private float dribbleSpeedMultiplier = 0.92f;

    [Header("Tackling")]
    [Tooltip("A lunge connects when the ball carrier is this close (world units).")]
    [SerializeField] private float tackleRange = 0.9f;
    [SerializeField] private float lungeSpeedMultiplier = 2.6f;
    [SerializeField] private float lungeDuration = 0.25f;
    [Tooltip("Seconds of slow movement after a lunge ends.")]
    [SerializeField] private float tackleRecovery = 0.35f;
    [Tooltip("Minimum seconds between lunges.")]
    [SerializeField] private float tackleCooldown = 1f;

    [Header("Shoulder charge (the ball carrier's tackle)")]
    [Tooltip("An opponent this close, and roughly in front, gets barged.")]
    [SerializeField] private float chargeRange = 1.0f;
    [Tooltip("Speed the barged opponent is thrown back at.")]
    [SerializeField] private float chargeKnockback = 6f;
    [SerializeField] private float chargeStunSeconds = 0.45f;
    [Tooltip("Minimum seconds between charges (also after a miss).")]
    [SerializeField] private float chargeCooldown = 1.5f;

    [Header("After a goal")]
    [Tooltip("How fast players run back to their kickoff spot (1 = walking pace).")]
    [SerializeField] private float returnSpeedMultiplier = 1.5f;

    [Header("Ball control")]
    [Tooltip("Fastest ball this player can trap. Faster balls bounce off. (AI keepers get a higher value.)")]
    [SerializeField] private float controlSpeed = 9f;

    [Header("Playable pitch bounds (world coordinates)")]
    [SerializeField] private Vector2 minimumPosition = new Vector2(-8.6f, -4.6f);
    [SerializeField] private Vector2 maximumPosition = new Vector2(8.6f, 4.6f);

    [Header("UI")]
    [SerializeField] private GameObject selectionIndicator;

    private Rigidbody2D rb;
    private Vector2 movementInput;
    private bool sprintHeld;
    private bool frozen;
    private Vector2 startFacing;
    private Vector2 velocity;

    private Vector2 lungeDirection;
    private float lungeTimer;
    private bool lungeResolved;
    private float recoverTimer;
    private float stunTimer;
    private float tackleReadyTime;
    private float chargeReadyTime;
    private bool returning;

    // Body direction, turns smoothly. The ball is carried in front of this.
    public Vector2 FacingDirection { get; private set; } = Vector2.right;

    // Last direction the player was told to move in (instant). Good for aiming kicks.
    public Vector2 LastInputDirection { get; private set; } = Vector2.right;

    // True while a human is steering this player (AI skips controlled players).
    public bool IsControlled { get; private set; }

    // Which team this player is on. TeamAI sets it for every player at startup.
    public TeamSide Side { get; private set; } = TeamSide.Blue;

    // Where this player was placed in the scene = their kickoff / "home" spot.
    public Vector2 StartPosition { get; private set; }

    public Vector2 Position => rb != null ? rb.position : (Vector2)transform.position;
    public Vector2 CurrentVelocity => velocity;
    public float ControlSpeed => controlSpeed;

    public bool IsTackling => lungeTimer > 0f;
    public bool IsStunned => stunTimer > 0f;
    // True while running back to the kickoff spot after a goal.
    public bool IsReturning => returning;

    // The ball carrier can barge an opponent instead of tackling.
    public bool CanShoulderCharge
    {
        get
        {
            SoccerBall ball = SoccerBall.Instance;
            return !frozen && !returning && lungeTimer <= 0f && stunTimer <= 0f &&
                   Time.time >= chargeReadyTime && ball != null && ball.Holder == this;
        }
    }

    public bool CanTackle => !frozen && lungeTimer <= 0f && stunTimer <= 0f && Time.time >= tackleReadyTime;

    // The ball cannot be picked up by this player before this time (after kicking or losing it).
    public float NoPickupUntil { get; private set; }
    public bool CanReceiveBall => !frozen && stunTimer <= 0f && Time.time >= NoPickupUntil;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
        StartPosition = transform.position;

        // Players face the opponent's half at kickoff.
        startFacing = StartPosition.x <= 0f ? Vector2.right : Vector2.left;
        FacingDirection = startFacing;
        LastInputDirection = startFacing;

        // Start with the ring hidden. SetControlled(true) turns it on for the player a human
        // is steering, so the AI team (which never calls SetControlled) never shows a ring.
        if (selectionIndicator != null)
        {
            selectionIndicator.SetActive(false);
        }
    }

    private void OnEnable()
    {
        if (!All.Contains(this))
        {
            All.Add(this);
        }
    }

    private void OnDisable()
    {
        All.Remove(this);
    }

    // ---------------------------------------------------------------- setup

    public void SetSide(TeamSide side)
    {
        Side = side;
    }

    // Set by TeamAI for each team's keeper. A keeper holding the ball can't be tackled and
    // the other team can't enter his box (see SoccerBall.ApplyKeeperBoxRule).
    public bool IsGoalkeeper { get; private set; }

    public void SetGoalkeeper(bool value)
    {
        IsGoalkeeper = value;
    }

    public void SetControlSpeed(float newControlSpeed)
    {
        controlSpeed = newControlSpeed;
    }

    public void SetControlled(bool isControlled)
    {
        IsControlled = isControlled;

        if (selectionIndicator != null)
        {
            selectionIndicator.SetActive(isControlled);
        }

        if (!isControlled)
        {
            SetMovement(Vector2.zero, false);
        }
    }

    // Used by MatchManager during countdowns, goal celebrations and results.
    public void SetFrozen(bool isFrozen)
    {
        frozen = isFrozen;

        if (frozen)
        {
            movementInput = Vector2.zero;
            sprintHeld = false;
            velocity = Vector2.zero;
            lungeTimer = 0f;
        }
    }

    public void SetMovement(Vector2 direction, bool isSprinting)
    {
        if (frozen)
        {
            return;
        }

        // Clamping prevents diagonal movement being faster.
        movementInput = Vector2.ClampMagnitude(direction, 1f);
        sprintHeld = isSprinting;

        if (movementInput.sqrMagnitude > 0.001f)
        {
            LastInputDirection = movementInput.normalized;
        }
    }

    // Teleport back to the kickoff spot and clear every timer.
    public void ResetToStart()
    {
        returning = false;
        chargeReadyTime = 0f;
        movementInput = Vector2.zero;
        sprintHeld = false;
        velocity = Vector2.zero;
        lungeTimer = 0f;
        recoverTimer = 0f;
        stunTimer = 0f;
        NoPickupUntil = 0f;
        FacingDirection = startFacing;
        LastInputDirection = startFacing;
        rb.position = StartPosition;
        transform.position = StartPosition;
    }

    // ------------------------------------------------------- tackle / stun

    // Start a lunge toward 'direction' (falls back to where the player is facing).
    // Returns false if the player can't tackle right now (cooldown, recovering, stunned).
    public bool TryStartTackle(Vector2 direction)
    {
        if (!CanTackle)
        {
            return false;
        }

        lungeDirection = direction.sqrMagnitude > 0.01f ? direction.normalized : FacingDirection;
        FacingDirection = lungeDirection;
        LastInputDirection = lungeDirection;

        lungeTimer = lungeDuration;
        lungeResolved = false;
        tackleReadyTime = Time.time + tackleCooldown;
        return true;
    }

    // Called by SoccerBall after a successful tackle so the winner keeps moving freely.
    public void EndLunge()
    {
        lungeTimer = 0f;
        recoverTimer = 0f;
    }

    public void Stun(float seconds)
    {
        stunTimer = Mathf.Max(stunTimer, seconds);
        lungeTimer = 0f;
    }

    // The ball carrier's tackle: a shoulder barge. It throws the nearest opponent in front of
    // you backwards and stuns them, and you keep the ball. Returns true if it hit someone.
    public bool TryShoulderCharge()
    {
        if (!CanShoulderCharge)
        {
            return false;
        }

        // The cooldown starts even when it misses, so it can't be spammed.
        chargeReadyTime = Time.time + chargeCooldown;

        PlayerMovement target = null;
        float bestSqr = chargeRange * chargeRange;

        foreach (PlayerMovement other in All)
        {
            if (other == this || other.Side == Side)
            {
                continue;
            }

            Vector2 toOther = other.Position - Position;
            float sqr = toOther.sqrMagnitude;
            if (sqr > bestSqr)
            {
                continue;
            }

            // Only opponents roughly in front of us.
            if (sqr > 0.0001f && Vector2.Dot(FacingDirection, toOther.normalized) < -0.2f)
            {
                continue;
            }

            bestSqr = sqr;
            target = other;
        }

        if (target == null)
        {
            return false;
        }

        Vector2 away = target.Position - Position;
        away = away.sqrMagnitude > 0.0001f ? away.normalized : FacingDirection;
        target.Knockback(away * chargeKnockback, chargeStunSeconds);
        return true;
    }

    // Throws this player in a direction and stuns them (they slide, then recover).
    public void Knockback(Vector2 launchVelocity, float stunSeconds)
    {
        velocity = launchVelocity;
        Stun(stunSeconds);
    }

    // ------------------------------------------------- run back after a goal

    // Unfreezes the player and sends them running back to their kickoff spot. They stop and
    // freeze themselves when they arrive (check IsReturning).
    public void BeginReturnToStart()
    {
        returning = true;
        frozen = false;
        movementInput = Vector2.zero;
        sprintHeld = false;
        lungeTimer = 0f;
        recoverTimer = 0f;
        stunTimer = 0f;
        NoPickupUntil = 0f;
    }

    private void StepReturn(float dt)
    {
        Vector2 toHome = StartPosition - rb.position;
        float distance = toHome.magnitude;

        if (distance < 0.08f)
        {
            FinishReturn();
            return;
        }

        Vector2 direction = toHome / distance;

        // Run, then ease off for the last metre so they don't stop dead.
        float easing = Mathf.Max(0.3f, Mathf.Clamp01(distance));
        Vector2 desired = direction * (walkSpeed * returnSpeedMultiplier * easing);
        velocity = Vector2.MoveTowards(velocity, desired, acceleration * dt);

        float current = Mathf.Atan2(FacingDirection.y, FacingDirection.x) * Mathf.Rad2Deg;
        float target = Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg;
        float next = Mathf.MoveTowardsAngle(current, target, turnSpeedDegrees * dt) * Mathf.Deg2Rad;
        FacingDirection = new Vector2(Mathf.Cos(next), Mathf.Sin(next));

        Vector2 step = velocity * dt;
        if (step.sqrMagnitude > distance * distance)
        {
            step = toHome;
        }

        rb.MovePosition(rb.position + step);
    }

    private void FinishReturn()
    {
        returning = false;
        frozen = true;
        velocity = Vector2.zero;
        movementInput = Vector2.zero;
        FacingDirection = startFacing;
        LastInputDirection = startFacing;
        rb.position = StartPosition;
        transform.position = StartPosition;
    }

    public void BlockPickup(float seconds)
    {
        NoPickupUntil = Mathf.Max(NoPickupUntil, Time.time + seconds);
    }

    private void CheckTackleContact(SoccerBall ball)
    {
        if (ball == null || lungeResolved)
        {
            return;
        }

        PlayerMovement carrier = ball.Holder;
        if (carrier == null || carrier == this || carrier.Side == Side)
        {
            return;
        }

        if ((carrier.Position - Position).sqrMagnitude > tackleRange * tackleRange)
        {
            return;
        }

        // One roll per lunge, so spamming or a long lunge can't brute-force a steal.
        lungeResolved = true;
        ball.ResolveTackle(this, carrier);
    }

    // ------------------------------------------------------------- movement

    private void FixedUpdate()
    {
        if (returning)
        {
            StepReturn(Time.fixedDeltaTime);
            return;
        }

        if (frozen)
        {
            velocity = Vector2.zero;
            return;
        }

        float dt = Time.fixedDeltaTime;
        SoccerBall ball = SoccerBall.Instance;

        if (lungeTimer > 0f)
        {
            lungeTimer -= dt;
            velocity = lungeDirection * (walkSpeed * lungeSpeedMultiplier);
            CheckTackleContact(ball);

            if (lungeTimer <= 0f)
            {
                recoverTimer = tackleRecovery;
            }
        }
        else if (stunTimer > 0f)
        {
            stunTimer -= dt;
            velocity = Vector2.MoveTowards(velocity, Vector2.zero, deceleration * dt);
        }
        else
        {
            UpdateFacing(dt);

            float speed = walkSpeed * (sprintHeld ? sprintMultiplier : 1f);

            if (ball != null && ball.Holder == this)
            {
                speed *= dribbleSpeedMultiplier;
            }

            if (recoverTimer > 0f)
            {
                recoverTimer -= dt;
                speed *= 0.4f;
            }

            Vector2 desired = movementInput * speed;
            float rate = desired.sqrMagnitude > velocity.sqrMagnitude ? acceleration : deceleration;
            velocity = Vector2.MoveTowards(velocity, desired, rate * dt);
        }

        Vector2 destination = rb.position + velocity * dt;

        // Keeper's box rule: the other team can't enter the box while the keeper has the ball.
        if (ball != null)
        {
            Vector2 allowed = ball.ApplyKeeperBoxRule(this, rb.position, destination);
            if (allowed != destination)
            {
                destination = allowed;
                velocity = (destination - rb.position) / dt;
            }
        }

        Vector2 clamped = new Vector2(
            Mathf.Clamp(destination.x, minimumPosition.x, maximumPosition.x),
            Mathf.Clamp(destination.y, minimumPosition.y, maximumPosition.y));

        // Hitting the edge of the pitch kills that component of speed.
        if (!Mathf.Approximately(clamped.x, destination.x)) velocity.x = 0f;
        if (!Mathf.Approximately(clamped.y, destination.y)) velocity.y = 0f;

        rb.MovePosition(clamped);
    }

    private void UpdateFacing(float dt)
    {
        if (movementInput.sqrMagnitude < 0.001f)
        {
            return;
        }

        float current = Mathf.Atan2(FacingDirection.y, FacingDirection.x) * Mathf.Rad2Deg;
        float target = Mathf.Atan2(movementInput.y, movementInput.x) * Mathf.Rad2Deg;
        float next = Mathf.MoveTowardsAngle(current, target, turnSpeedDegrees * dt) * Mathf.Deg2Rad;
        FacingDirection = new Vector2(Mathf.Cos(next), Mathf.Sin(next));
    }
}