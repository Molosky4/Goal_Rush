using UnityEngine;

// Code-driven animation for the (single, front-facing) player sprites. No animation clips.
// Add it to the root of the Player prefab, next to PlayerMovement. It reads PlayerMovement
// and SoccerBall and never changes them, so it can't affect gameplay.
//
// What it animates:
//   running   hop bounce, left/right rock, squash and stretch, lean into the run
//   idle      slow breathing
//   tackle    the player tips over and slides, then springs back up
//   stunned   shakes and blinks
//   ball      small squash when they trap the ball, small stretch when they kick it
//   selected  a little hop when you take control of the player
//   goal      the scoring team hops during the celebration
//   shadow    ground shadow that shrinks and fades while the player is in the air
//
// SETUP: nothing to build. On Awake it creates a child called "Visual" that holds the sprite
// (copied from the SpriteRenderer on the root, which it then turns off) and a "Shadow" child.
// If you'd rather build the Visual yourself, assign it below; the script then leaves your
// sprite alone and only adds the shadow if the slot is empty.
[RequireComponent(typeof(PlayerMovement))]
public class PlayerAnimator : MonoBehaviour
{
    [Header("Setup (leave empty to build automatically)")]
    [Tooltip("Child object holding the SpriteRenderer. Empty = created for you.")]
    [SerializeField] private Transform visual;
    [Tooltip("Ground shadow. Empty = created for you.")]
    [SerializeField] private Transform shadow;
    [SerializeField] private bool createShadow = true;
    [Tooltip("Local Y of the player's feet. Squash, lean and tackle pivot around this point.")]
    [SerializeField] private float feetY = -0.4f;

    [Header("Running")]
    [Tooltip("World units travelled per hop. Smaller = quicker steps.")]
    [SerializeField] private float unitsPerBounce = 0.8f;
    [SerializeField] private float bobHeight = 0.07f;
    [Tooltip("Degrees the body rocks left and right with each step.")]
    [SerializeField] private float rockDegrees = 4f;
    [Tooltip("Squash and stretch amount (0.06 = 6%).")]
    [SerializeField] private float stretchAmount = 0.06f;
    [Tooltip("Degrees of lean at full run speed. Leans in the direction of travel.")]
    [SerializeField] private float leanDegrees = 10f;
    [Tooltip("Speed that counts as a full run for the lean (about the sprint speed).")]
    [SerializeField] private float referenceSpeed = 6f;

    [Header("Idle")]
    [SerializeField] private float breatheAmount = 0.018f;
    [SerializeField] private float breatheSpeed = 2.2f;

    [Header("Tackle")]
    [Tooltip("How far the player tips over when lunging sideways.")]
    [SerializeField] private float slideDegrees = 70f;

    [Header("Stunned")]
    [SerializeField] private float stunShakeDegrees = 8f;
    [SerializeField] private float stunBlinkRate = 8f;
    [SerializeField, Range(0.2f, 1f)] private float stunBlinkAlpha = 0.5f;

    [Header("Hops (selection and goal celebration)")]
    [SerializeField] private float selectHopSpeed = 2.7f;
    [SerializeField] private float celebrateHopSpeed = 3.8f;
    [SerializeField] private float hopGravity = 30f;

    [Header("Ball reactions")]
    [Tooltip("Squash when the player gets the ball.")]
    [SerializeField] private float trapSquash = 2.5f;
    [Tooltip("Stretch when the player kicks or loses the ball with speed.")]
    [SerializeField] private float kickStretch = 4f;
    [SerializeField] private float kickMinBallSpeed = 2.5f;

    [Header("Shadow")]
    [SerializeField] private Vector2 shadowSize = new Vector2(0.6f, 0.6f);
    [SerializeField, Range(0f, 1f)] private float shadowAlpha = 0.35f;
    [Tooltip("How quickly the shadow shrinks as the player rises.")]
    [SerializeField] private float shadowShrink = 3f;

    private PlayerMovement movement;
    private SpriteRenderer visualRenderer;
    private SpriteRenderer shadowRenderer;
    private Vector3 baseScale = Vector3.one;
    private Color baseColor = Color.white;

    // Smoothed state
    private float phase;            // 1.0 = one hop
    private float runBlend;
    private float leanAngle;
    private float tackleBlend;
    private float stunBlend;
    private float breatheOffset;

    // Springy "pop" (squash / stretch kicks from events)
    private float popValue;
    private float popVelocity;

    // Hop (ballistic, in world units)
    private float hopY;
    private float hopVelocity;
    private bool airborne;
    private float nextCelebrateHop;

    // Previous-frame flags for spotting events
    private bool wasHolding;
    private bool wasTackling;
    private bool wasControlled;

    private static Sprite shadowSprite;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        shadowSprite = null;
    }

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();

        // Different phase per player so the team doesn't bounce in lockstep.
        phase = Random.value;
        breatheOffset = Random.value * 10f;

        SpriteRenderer rootRenderer = GetComponent<SpriteRenderer>();

        if (visual == null)
        {
            if (rootRenderer == null)
            {
                Debug.LogError("PlayerAnimator on " + name + ": no SpriteRenderer on the root and no Visual assigned. Animation disabled.", this);
                enabled = false;
                return;
            }

            visual = BuildVisualFrom(rootRenderer);
        }

        visualRenderer = visual.GetComponent<SpriteRenderer>();
        baseScale = visual.localScale;

        if (visualRenderer != null)
        {
            baseColor = visualRenderer.color;
        }

        if (shadow == null && createShadow)
        {
            shadow = BuildShadow(rootRenderer != null ? rootRenderer : visualRenderer);
        }

        if (shadow != null)
        {
            shadowRenderer = shadow.GetComponent<SpriteRenderer>();
        }
    }

    // ------------------------------------------------------------ auto setup

    private Transform BuildVisualFrom(SpriteRenderer source)
    {
        GameObject child = new GameObject("Visual");
        child.transform.SetParent(transform, false);

        SpriteRenderer copy = child.AddComponent<SpriteRenderer>();
        copy.sprite = source.sprite;
        copy.color = source.color;
        copy.sharedMaterial = source.sharedMaterial;
        copy.sortingLayerID = source.sortingLayerID;
        copy.sortingOrder = source.sortingOrder;
        copy.flipX = source.flipX;
        copy.flipY = source.flipY;

        // The root sprite would draw a second, still copy of the player.
        source.enabled = false;
        return child.transform;
    }

    private Transform BuildShadow(SpriteRenderer reference)
    {
        GameObject child = new GameObject("Shadow");
        child.transform.SetParent(transform, false);

        // A little behind (larger Z) so the selection ring, which sits at the same sorting
        // order, always draws on top of the shadow.
        child.transform.localPosition = new Vector3(0f, feetY, 0.05f);
        child.transform.localScale = new Vector3(shadowSize.x, shadowSize.y, 1f);

        SpriteRenderer renderer = child.AddComponent<SpriteRenderer>();
        renderer.sprite = GetShadowSprite();
        renderer.color = new Color(0f, 0f, 0f, shadowAlpha);

        if (reference != null)
        {
            renderer.sortingLayerID = reference.sortingLayerID;
            renderer.sortingOrder = reference.sortingOrder - 1;
        }

        return child.transform;
    }

    // A soft oval, drawn once in code so no art file is needed.
    private static Sprite GetShadowSprite()
    {
        if (shadowSprite != null)
        {
            return shadowSprite;
        }

        const int width = 64;
        const int height = 32;
        Texture2D texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
        texture.wrapMode = TextureWrapMode.Clamp;
        texture.filterMode = FilterMode.Bilinear;

        Color32[] pixels = new Color32[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                float nx = ((x + 0.5f) / width) * 2f - 1f;
                float ny = ((y + 0.5f) / height) * 2f - 1f;
                float distance = Mathf.Sqrt(nx * nx + ny * ny);
                float alpha = Mathf.Clamp01((1f - distance) / 0.35f);   // soft edge
                pixels[y * width + x] = new Color32(255, 255, 255, (byte)(alpha * 255f));
            }
        }

        texture.SetPixels32(pixels);
        texture.Apply();

        // 64 pixels per unit: the sprite is 1 x 0.5 world units before the scale is applied.
        shadowSprite = Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), 64f);
        return shadowSprite;
    }

    // -------------------------------------------------------------- animation

    private static float Damp(float current, float target, float rate, float dt)
    {
        return Mathf.Lerp(current, target, 1f - Mathf.Exp(-rate * dt));
    }

    private void LateUpdate()
    {
        float dt = Time.deltaTime;
        if (dt <= 0f)
        {
            return;   // paused
        }

        Vector2 velocity = movement.CurrentVelocity;
        float speed = velocity.magnitude;
        bool tackling = movement.IsTackling;
        bool stunned = movement.IsStunned;

        DetectEvents(tackling);
        UpdateHop(dt);
        UpdatePop(dt);

        // ---- running / idle
        bool running = speed > 0.4f && !tackling && !stunned;
        runBlend = Damp(runBlend, running ? 1f : 0f, 12f, dt);
        phase += (speed / Mathf.Max(0.1f, unitsPerBounce)) * dt;

        float wave = Mathf.Abs(Mathf.Sin(phase * Mathf.PI));   // 0 = foot planted, 1 = top of hop
        float swing = Mathf.Sin(phase * Mathf.PI);             // alternates left / right every hop

        float bob = wave * bobHeight * runBlend;
        float scaleY = 1f + (wave - 0.5f) * 2f * stretchAmount * runBlend;
        float scaleX = 2f - scaleY;
        float angle = swing * rockDegrees * runBlend;

        float leanTarget = -Mathf.Clamp(velocity.x / referenceSpeed, -1f, 1f) * leanDegrees;
        leanAngle = Damp(leanAngle, leanTarget, 10f, dt);
        angle += leanAngle;

        float breathe = Mathf.Sin(Time.time * breatheSpeed + breatheOffset) * breatheAmount * (1f - runBlend);
        scaleY += breathe;
        scaleX -= breathe * 0.6f;

        // ---- tackle: tip over toward the lunge, flatten a little, drop to the ground
        tackleBlend = Damp(tackleBlend, tackling ? 1f : 0f, 20f, dt);
        if (tackleBlend > 0.001f)
        {
            float side = Mathf.Clamp(movement.FacingDirection.x * 1.5f, -1f, 1f);
            angle = Mathf.Lerp(angle, -slideDegrees * side, tackleBlend);
            scaleY = Mathf.Lerp(scaleY, 0.82f, tackleBlend);
            scaleX = Mathf.Lerp(scaleX, 1.15f, tackleBlend);
            bob = Mathf.Lerp(bob, -0.04f, tackleBlend);
        }

        // ---- stunned: shake and blink
        stunBlend = Damp(stunBlend, stunned ? 1f : 0f, 15f, dt);
        if (stunBlend > 0.001f)
        {
            angle += Mathf.Sin(Time.time * 38f) * stunShakeDegrees * stunBlend;
        }

        // ---- spring pop and hop
        scaleY *= 1f + popValue;
        scaleX *= 1f - popValue * 0.7f;

        float height = bob + hopY;

        ApplyPose(scaleX, scaleY, angle, height);
        ApplyShadow(height, tackleBlend);
        ApplyBlink(stunned);
    }

    private void DetectEvents(bool tackling)
    {
        SoccerBall ball = SoccerBall.Instance;

        bool holding = ball != null && ball.Holder == movement;
        if (holding && !wasHolding)
        {
            popVelocity -= trapSquash;                 // squash: just got the ball
        }
        else if (!holding && wasHolding && ball != null && ball.Velocity.magnitude > kickMinBallSpeed)
        {
            popVelocity += kickStretch;                // stretch: just kicked it
        }
        wasHolding = holding;

        if (wasTackling && !tackling)
        {
            popVelocity += 2f;                         // spring back up after the slide
        }
        wasTackling = tackling;

        bool controlled = movement.IsControlled;
        if (controlled && !wasControlled)
        {
            StartHop(selectHopSpeed);                  // "it's you" hop
        }
        wasControlled = controlled;

        // Goal celebration: the team that scored hops. SoccerBall rests in the net, so which
        // side of the pitch it's on tells us who scored (Blue attacks +x, Red attacks -x).
        MatchManager match = MatchManager.Instance;
        if (match != null && match.State == MatchState.GoalCelebration && ball != null && !airborne &&
            Time.time >= nextCelebrateHop)
        {
            TeamSide scorer = ball.transform.position.x > 0f ? TeamSide.Blue : TeamSide.Red;
            if (movement.Side == scorer)
            {
                StartHop(celebrateHopSpeed);
                nextCelebrateHop = Time.time + Random.Range(0.45f, 0.75f);
            }
        }
    }

    private void StartHop(float speed)
    {
        if (airborne)
        {
            return;
        }

        airborne = true;
        hopVelocity = speed;
    }

    private void UpdateHop(float dt)
    {
        if (!airborne)
        {
            return;
        }

        hopVelocity -= hopGravity * dt;
        hopY += hopVelocity * dt;

        if (hopY <= 0f)
        {
            hopY = 0f;
            hopVelocity = 0f;
            airborne = false;
            popVelocity -= 2f;                         // landing squash
        }
    }

    // A damped spring: events push popVelocity, the spring settles popValue back to 0.
    private void UpdatePop(float dt)
    {
        const float stiffness = 250f;
        const float damping = 14f;

        popVelocity += (-stiffness * popValue - damping * popVelocity) * dt;
        popValue = Mathf.Clamp(popValue + popVelocity * dt, -0.35f, 0.35f);
    }

    // Scale and rotate around the FEET (not the sprite centre) so the player never sinks into
    // or floats off the ground when squashing or tipping over.
    private void ApplyPose(float scaleX, float scaleY, float angleDegrees, float height)
    {
        float sx = scaleX * baseScale.x;
        float sy = scaleY * baseScale.y;

        Vector2 scaledPivot = new Vector2(0f, sy * feetY);
        float radians = angleDegrees * Mathf.Deg2Rad;
        float cos = Mathf.Cos(radians);
        float sin = Mathf.Sin(radians);
        Vector2 rotatedPivot = new Vector2(cos * scaledPivot.x - sin * scaledPivot.y,
                                           sin * scaledPivot.x + cos * scaledPivot.y);

        // Choose the position that keeps the feet point where it was.
        Vector2 feet = new Vector2(0f, feetY);
        Vector2 position = feet - rotatedPivot;
        position.y += height;

        visual.localPosition = new Vector3(position.x, position.y, visual.localPosition.z);
        visual.localRotation = Quaternion.Euler(0f, 0f, angleDegrees);
        visual.localScale = new Vector3(sx, sy, baseScale.z);
    }

    private void ApplyShadow(float height, float tackleAmount)
    {
        if (shadow == null)
        {
            return;
        }

        float shrink = 1f - Mathf.Clamp01(height * shadowShrink);
        float widen = Mathf.Lerp(1f, 1.3f, tackleAmount);

        shadow.localPosition = new Vector3(0f, feetY, shadow.localPosition.z);
        shadow.localScale = new Vector3(shadowSize.x * shrink * widen, shadowSize.y * shrink, 1f);

        if (shadowRenderer != null)
        {
            Color color = shadowRenderer.color;
            color.a = shadowAlpha * Mathf.Lerp(0.5f, 1f, shrink);
            shadowRenderer.color = color;
        }
    }

    private void ApplyBlink(bool stunned)
    {
        if (visualRenderer == null)
        {
            return;
        }

        Color color = baseColor;

        if (stunned)
        {
            bool dim = Mathf.Sin(Time.time * stunBlinkRate * Mathf.PI * 2f) > 0f;
            color.a = baseColor.a * (dim ? stunBlinkAlpha : 1f);
        }

        visualRenderer.color = color;
    }
}
