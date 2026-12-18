using UnityEngine;

// Attach this to the soccer ball root along with a Dynamic Rigidbody2D.
//
// v4: pickup radius and tackle odds follow the Difficulty setting, sounds follow the Pitch
// volume slider. (v3: POSSESSION. A player who reaches a slow, loose ball picks it up and carries it at
// their feet until they pass, shoot, or lose it to a tackle. While carried, the ball's
// Rigidbody2D is switched to Kinematic so nothing else can push it; when released it
// switches back to Dynamic. Applies to every player on the pitch, human or AI.)
[RequireComponent(typeof(Rigidbody2D))]
public class SoccerBall : MonoBehaviour
{
    // There is exactly one ball. Players and AI find it through this.
    public static SoccerBall Instance { get; private set; }

    // Raised when a player takes possession (pickup or tackle).
    public event System.Action<PlayerMovement> Possessed;

    [Header("Kicking")]
    [SerializeField] private float kickRange = 0.9f;
    [SerializeField] private float passImpulse = 4f;
    [SerializeField] private float shotImpulse = 8f;

    [Header("Possession")]
    [Tooltip("A loose ball this close to a player can be picked up.")]
    [SerializeField] private float pickupRadius = 0.6f;
    [Tooltip("How far in front of the carrier's feet the ball sits.")]
    [SerializeField] private float dribbleOffset = 0.4f;
    [Tooltip("How tightly the ball follows the feet (higher = tighter).")]
    [SerializeField] private float dribbleFollowRate = 22f;
    [Tooltip("The carried ball can't go past these |x|,|y| limits, so you can't walk it into the goal.")]
    [SerializeField] private Vector2 carryBounds = new Vector2(8.8f, 4.8f);
    [Tooltip("After kicking, the kicker can't instantly grab the ball again.")]
    [SerializeField] private float kickerPickupLock = 0.35f;

    [Header("Tackling")]
    [Tooltip("Success chance when the ball is on the far side of the carrier's body (tackle from behind or shielded).")]
    [SerializeField, Range(0f, 1f)] private float tackleMinChance = 0.35f;
    [Tooltip("Success chance when the ball is exposed toward the tackler.")]
    [SerializeField, Range(0f, 1f)] private float tackleMaxChance = 0.95f;
    [SerializeField] private float tackledStunSeconds = 0.5f;
    [SerializeField] private float tackledPickupLock = 0.8f;

    [Header("Goalkeeper box (matches the big box drawn on the pitch)")]
    [Tooltip("While a keeper holds the ball: he can't be tackled, and the other team can't enter his box.")]
    [SerializeField] private float keeperBoxDepth = 2.5f;
    [SerializeField] private float keeperBoxHalfWidth = 2.8f;
    [SerializeField] private float goalLineX = 9f;

    [Header("Pass power (a targeted pass is hit just hard enough to reach the teammate)")]
    [Tooltip("How fast the ball should still be rolling when it reaches the teammate.")]
    [SerializeField] private float passArrivalSpeed = 3.5f;
    [SerializeField] private float passMinSpeed = 4f;
    [SerializeField] private float passMaxSpeed = 11f;

    [Header("Optional sound hooks: leave empty for now")]
    [SerializeField] private AudioSource audioSource;
    [SerializeField] private AudioClip kickSound;
    [SerializeField] private AudioClip tackleSound;

    private Rigidbody2D rb;
    private float possessedAt;

    private Rigidbody2D Body
    {
        get
        {
            if (rb == null)
            {
                rb = GetComponent<Rigidbody2D>();
            }
            return rb;
        }
    }

    // Who is carrying the ball right now (null = loose).
    public PlayerMovement Holder { get; private set; }

    // Who touched it last (carried, kicked or tackled).
    public PlayerMovement LastHolder { get; private set; }

    public float HeldDuration => Holder != null ? Time.time - possessedAt : 0f;
    public Vector2 Position => Body.position;
    public Vector2 Velocity => Holder != null ? Vector2.zero : Body.linearVelocity;
    public float KickRange => kickRange;

    private void Awake()
    {
        Instance = this;

        if (audioSource == null)
        {
            audioSource = GetComponent<AudioSource>();
        }
    }

    private void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
        }
    }

    private void FixedUpdate()
    {
        if (Holder != null)
        {
            Carry();
            return;
        }

        // No pickups during countdowns, goal celebrations or results.
        if (!MatchManager.InputAllowed)
        {
            return;
        }

        TryAutoPickup();
    }

    // ----------------------------------------------------------- possession

    private void TryAutoPickup()
    {
        Vector2 ballPosition = Body.position;
        float ballSpeed = Body.linearVelocity.magnitude;

        PlayerMovement best = null;
        float bestSqr = float.MaxValue;
        DifficultyProfile profile = GameSettings.Profile;

        foreach (PlayerMovement player in PlayerMovement.All)
        {
            if (!player.CanReceiveBall || ballSpeed > player.ControlSpeed)
            {
                continue;
            }

            // Difficulty: on Hard it is harder for your team to collect a loose ball.
            float scale = player.Side == TeamSide.Blue ? profile.humanPickupScale : profile.aiPickupScale;
            float radius = pickupRadius * scale;

            float sqr = (player.Position - ballPosition).sqrMagnitude;
            if (sqr <= radius * radius && sqr < bestSqr)
            {
                bestSqr = sqr;
                best = player;
            }
        }

        if (best != null)
        {
            Possess(best);
        }
    }

    private void Possess(PlayerMovement player)
    {
        Holder = player;
        LastHolder = player;
        possessedAt = Time.time;

        Body.linearVelocity = Vector2.zero;
        Body.angularVelocity = 0f;
        Body.bodyType = RigidbodyType2D.Kinematic;

        Possessed?.Invoke(player);
    }

    private void Release()
    {
        if (Holder == null)
        {
            return;
        }

        Holder = null;
        Body.bodyType = RigidbodyType2D.Dynamic;
        Body.linearVelocity = Vector2.zero;
    }

    // The carried ball sits in front of the way the player FACES. If he kicks a different way
    // (a keeper facing his own goal clearing upfield, any backward pass) the ball would start
    // on the wrong side of him, hit his own collider and be knocked the wrong way, sometimes
    // into his own net. So just before a kick the ball is moved to the front of the kick.
    private void PlaceInFront(PlayerMovement kicker, Vector2 direction)
    {
        if (Holder != kicker || direction.sqrMagnitude < 0.0001f)
        {
            return;
        }

        Vector2 point = kicker.Position + direction.normalized * dribbleOffset;
        point.x = Mathf.Clamp(point.x, -carryBounds.x, carryBounds.x);
        point.y = Mathf.Clamp(point.y, -carryBounds.y, carryBounds.y);
        Body.position = point;
        transform.position = point;
    }

    private void Carry()
    {
        if (!Holder.isActiveAndEnabled)
        {
            Release();
            return;
        }

        Vector2 target = Holder.Position + Holder.FacingDirection * dribbleOffset;
        target.x = Mathf.Clamp(target.x, -carryBounds.x, carryBounds.x);
        target.y = Mathf.Clamp(target.y, -carryBounds.y, carryBounds.y);

        float blend = 1f - Mathf.Exp(-dribbleFollowRate * Time.fixedDeltaTime);
        Body.MovePosition(Vector2.Lerp(Body.position, target, blend));
    }

    // --------------------------------------------------------------- kicking

    // Pass or shoot. Works if 'kicker' is carrying the ball, or if the ball is loose and
    // within kick range. Returns false if the ball is held by someone else or out of reach.
    public bool TryKick(PlayerMovement kicker, Vector2 direction, bool shoot)
    {
        if (Holder != null && Holder != kicker)
        {
            return false;
        }

        if (Holder == null && (Body.position - kicker.Position).sqrMagnitude > kickRange * kickRange)
        {
            return false;
        }

        if (direction.sqrMagnitude < 0.001f)
        {
            direction = kicker.LastInputDirection;
        }

        PlaceInFront(kicker, direction);
        Release();

        // Stop any previous roll, then give the ball a fresh impulse.
        Body.linearVelocity = Vector2.zero;
        Body.AddForce(direction.normalized * (shoot ? shotImpulse : passImpulse), ForceMode2D.Impulse);

        LastHolder = kicker;
        kicker.BlockPickup(kickerPickupLock);

        if (kickSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(kickSound, GameSettings.PitchVolume);
        }

        return true;
    }

    // A pass aimed at a point (a teammate). The speed is worked out from the ball's drag so
    // it arrives at that point still rolling at Pass Arrival Speed: short passes are gentle,
    // long passes are firm. Returns false if this player can't kick the ball.
    public bool TryPass(PlayerMovement kicker, Vector2 targetPoint)
    {
        if (Holder != null && Holder != kicker)
        {
            return false;
        }

        if (Holder == null && (Body.position - kicker.Position).sqrMagnitude > kickRange * kickRange)
        {
            return false;
        }

        Vector2 toTarget = targetPoint - Body.position;
        float distance = toTarget.magnitude;
        Vector2 direction = distance > 0.05f ? toTarget / distance : kicker.LastInputDirection;

        PlaceInFront(kicker, direction);
        Release();

        // With linear drag d the ball slows by d per unit travelled, so to arrive at speed
        // vArrive over a distance D it must leave at vArrive + d * D.
        float speed = Mathf.Clamp(passArrivalSpeed + Body.linearDamping * distance, passMinSpeed, passMaxSpeed);
        Body.linearVelocity = direction * speed;

        LastHolder = kicker;
        kicker.BlockPickup(kickerPickupLock);

        if (kickSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(kickSound, GameSettings.PitchVolume);
        }

        return true;
    }

    // ----------------------------------------------------- goalkeeper's box

    // Called by PlayerMovement every physics step. While a goalkeeper has the ball, players
    // of the OTHER team can't walk into his box (and are walked out if they were inside).
    // Returns the position the player is allowed to move to.
    public Vector2 ApplyKeeperBoxRule(PlayerMovement player, Vector2 from, Vector2 to)
    {
        PlayerMovement keeper = Holder;
        if (keeper == null || !keeper.IsGoalkeeper || keeper.Side == player.Side)
        {
            return to;
        }

        // Blue defends the left goal (-X), Red the right goal (+X).
        float goalX = keeper.Side == TeamSide.Blue ? -goalLineX : goalLineX;
        float inward = -Mathf.Sign(goalX);

        if (!InKeeperBox(from, goalX, inward))
        {
            if (!InKeeperBox(to, goalX, inward))
            {
                return to;
            }

            // Trying to step in: slide along the edge instead.
            Vector2 keepX = new Vector2(from.x, to.y);
            Vector2 keepY = new Vector2(to.x, from.y);
            bool xOk = !InKeeperBox(keepX, goalX, inward);
            bool yOk = !InKeeperBox(keepY, goalX, inward);

            if (xOk && yOk)
            {
                return (keepX - from).sqrMagnitude > (keepY - from).sqrMagnitude ? keepX : keepY;
            }

            if (xOk) return keepX;
            if (yOk) return keepY;
            return from;
        }

        // Already inside when the keeper grabbed it: walk out through the nearest edge.
        float depth = (from.x - goalX) * inward;
        float outX = keeperBoxDepth - depth;
        float outY = keeperBoxHalfWidth - Mathf.Abs(from.y);
        float step = 5f * Time.fixedDeltaTime;

        if (outX <= outY)
        {
            return new Vector2(from.x + inward * step, from.y);
        }

        float sign = from.y >= 0f ? 1f : -1f;
        return new Vector2(from.x, from.y + sign * step);
    }

    private bool InKeeperBox(Vector2 point, float goalX, float inward)
    {
        float depth = (point.x - goalX) * inward;
        return depth < keeperBoxDepth && Mathf.Abs(point.y) < keeperBoxHalfWidth;
    }

    // ------------------------------------------------------------- tackling

    // Called by PlayerMovement once per lunge, the moment the tackler reaches the carrier.
    // Success depends on how exposed the ball is: from the front it nearly always works;
    // from behind (carrier's body shielding the ball) it often fails.
    public bool ResolveTackle(PlayerMovement tackler, PlayerMovement carrier)
    {
        if (Holder != carrier)
        {
            return false;
        }

        // A goalkeeper who has the ball can't be tackled.
        if (carrier.IsGoalkeeper)
        {
            return false;
        }

        Vector2 carrierPosition = carrier.Position;
        Vector2 toBall = Body.position - carrierPosition;
        Vector2 toTackler = tackler.Position - carrierPosition;

        float exposure = 0.5f;
        if (toBall.sqrMagnitude > 0.0001f && toTackler.sqrMagnitude > 0.0001f)
        {
            exposure = (Vector2.Dot(toBall.normalized, toTackler.normalized) + 1f) * 0.5f;
        }

        float chance = Mathf.Lerp(tackleMinChance, tackleMaxChance, exposure);

        // Difficulty: opponents win the ball more often on Hard, you win it more often on Easy.
        chance = Mathf.Clamp(chance + GameSettings.TackleBonus(tackler.Side), 0.05f, 0.98f);
        if (Random.value > chance)
        {
            return false;
        }

        carrier.Stun(tackledStunSeconds);
        carrier.BlockPickup(tackledPickupLock);

        Release();
        Possess(tackler);
        tackler.EndLunge();

        if (tackleSound != null && audioSource != null)
        {
            audioSource.PlayOneShot(tackleSound, GameSettings.PitchVolume);
        }

        return true;
    }

    // -------------------------------------------------------------- resets

    // Put the ball somewhere (usually the center spot), drop it, and stop it dead.
    public void ResetTo(Vector2 position)
    {
        Release();
        Holder = null;

        Body.linearVelocity = Vector2.zero;
        Body.angularVelocity = 0f;
        Body.position = position;
        transform.position = position;
    }
}

