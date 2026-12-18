using UnityEngine;
using UnityEngine.InputSystem;

// Attach this to an empty GameObject named BlueTeam.
// Human control for the Blue team using the NEW Unity Input System.
// Keyboard AND gamepad bindings are created in code, so there is no
// Input Actions asset to wire up and both devices work at the same time.
//
//   Action   Keyboard          Gamepad
//   Move     WASD / Arrows     Left stick / D-pad
//   Pass     E                 A / Cross      (south button)
//   Shoot    Space             X / Square     (west button)
//   Tackle   F                 B / Circle     (east button)
//   Switch   Q                 Y / Triangle or R1
//   Sprint   Left Shift        Right trigger
//
// Tackle = a short lunge toward where you are pushing (or facing). Press it when you are
// close to the opponent carrying the ball. It has a cooldown and leaves you slow for a
// moment if you miss, so don't spam it. To PRESSURE without committing, just run at the
// carrier and stay goal-side of them.
public class TeamController : MonoBehaviour
{
    [Header("Your five controllable players. Element 0 is who you start as.")]
    [SerializeField] private PlayerMovement[] players = new PlayerMovement[5];

    [Header("Ball")]
    [SerializeField] private SoccerBall soccerBall;

    [Header("Which element is the goalkeeper (never auto-selected by Switch)")]
    [SerializeField] private int goalkeeperIndex = 4;

    [Header("Pass targeting")]
    [Tooltip("Only teammates inside this cone (degrees, each side) of where you are facing can be picked.")]
    [SerializeField, Range(10f, 90f)] private float passConeAngle = 70f;
    [SerializeField] private float passMinDistance = 1f;
    [SerializeField] private float passMaxDistance = 13f;
    [Tooltip("Degrees of 'off-line' that one unit of distance costs. Higher = nearer teammates are preferred.")]
    [SerializeField] private float passDistanceWeight = 1.5f;
    [Tooltip("Extra cost for a teammate whose passing lane has an opponent standing in it.")]
    [SerializeField] private float passBlockedPenalty = 15f;

    [Header("Tackle assist")]
    [Tooltip("When an opponent is carrying the ball this close, your tackle lunges at them.")]
    [SerializeField] private float tackleAssistRange = 2.2f;
    [Tooltip("...as long as you are not pushing more than this many degrees away from them.")]
    [SerializeField, Range(20f, 180f)] private float tackleAssistAngle = 80f;

    [Header("Switching")]
    [Tooltip("When a teammate (not the keeper) gets the ball, control jumps to them automatically.")]
    [SerializeField] private bool autoSwitchOnReceive = true;

    private InputAction moveAction;
    private InputAction shootAction;
    private InputAction passAction;
    private InputAction tackleAction;
    private InputAction switchAction;
    private InputAction sprintAction;

    private int activePlayerIndex;

    private void Awake()
    {
        moveAction = new InputAction("Move", InputActionType.Value, expectedControlType: "Vector2");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/upArrow")
            .With("Down", "<Keyboard>/downArrow")
            .With("Left", "<Keyboard>/leftArrow")
            .With("Right", "<Keyboard>/rightArrow");
        moveAction.AddBinding("<Gamepad>/leftStick").WithProcessor("stickDeadzone");
        moveAction.AddBinding("<Gamepad>/dpad");

        shootAction = new InputAction("Shoot", InputActionType.Button);
        shootAction.AddBinding("<Keyboard>/space");
        shootAction.AddBinding("<Gamepad>/buttonWest");

        passAction = new InputAction("Pass", InputActionType.Button);
        passAction.AddBinding("<Keyboard>/e");
        passAction.AddBinding("<Gamepad>/buttonSouth");

        tackleAction = new InputAction("Tackle", InputActionType.Button);
        tackleAction.AddBinding("<Keyboard>/f");
        tackleAction.AddBinding("<Gamepad>/buttonEast");

        switchAction = new InputAction("Switch", InputActionType.Button);
        switchAction.AddBinding("<Keyboard>/q");
        switchAction.AddBinding("<Gamepad>/buttonNorth");
        switchAction.AddBinding("<Gamepad>/rightShoulder");

        sprintAction = new InputAction("Sprint", InputActionType.Button);
        sprintAction.AddBinding("<Keyboard>/leftShift");
        sprintAction.AddBinding("<Keyboard>/rightShift");
        sprintAction.AddBinding("<Gamepad>/rightTrigger");
    }

    private void OnEnable()
    {
        moveAction.Enable();
        shootAction.Enable();
        passAction.Enable();
        tackleAction.Enable();
        switchAction.Enable();
        sprintAction.Enable();
    }

    private void OnDisable()
    {
        moveAction.Disable();
        shootAction.Disable();
        passAction.Disable();
        tackleAction.Disable();
        switchAction.Disable();
        sprintAction.Disable();
    }

    private void OnDestroy()
    {
        if (soccerBall != null)
        {
            soccerBall.Possessed -= OnBallPossessed;
        }

        moveAction.Dispose();
        shootAction.Dispose();
        passAction.Dispose();
        tackleAction.Dispose();
        switchAction.Dispose();
        sprintAction.Dispose();
    }

    private void Start()
    {
        // Always check the actual Inspector array: Unity keeps already-serialized
        // array sizes when a script's default changes.
        if (players == null || players.Length != 5)
        {
            Debug.LogError("TeamController: set Players Size to 5 in the Inspector.", this);
            enabled = false;
            return;
        }

        for (int i = 0; i < players.Length; i++)
        {
            if (players[i] == null)
            {
                Debug.LogError($"TeamController: assign BluePlayer_{i + 1} to Players Element {i}.", this);
                enabled = false;
                return;
            }
        }

        if (soccerBall != null)
        {
            soccerBall.Possessed += OnBallPossessed;
        }

        SelectPlayer(0);
    }

    private void Update()
    {
        PlayerMovement activePlayer = players[activePlayerIndex];

        // Ignore input during countdowns, goal celebrations, pause and results.
        if (!MatchManager.InputAllowed)
        {
            activePlayer.SetMovement(Vector2.zero, false);
            return;
        }

        if (switchAction.WasPressedThisFrame())
        {
            SwitchPlayer();
            activePlayer = players[activePlayerIndex];
        }

        Vector2 move = moveAction.ReadValue<Vector2>();
        activePlayer.SetMovement(move, sprintAction.IsPressed());

        // Where the stick/keys point right now; falls back to the last direction you moved.
        Vector2 aim = move.sqrMagnitude > 0.01f ? move.normalized : activePlayer.LastInputDirection;

        // Tackle button:
        //   - You have the ball: shoulder-charge the opponent who is challenging you.
        //   - You don't: lunge at the opponent carrying it (aimed for you when they are close).
        if (tackleAction.WasPressedThisFrame())
        {
            if (soccerBall != null && soccerBall.Holder == activePlayer)
            {
                activePlayer.TryShoulderCharge();
            }
            else
            {
                activePlayer.TryStartTackle(GetTackleDirection(activePlayer, move, aim));
            }
        }

        if (soccerBall == null)
        {
            return;
        }

        // Pass: assisted toward the teammate closest to where you are aiming.
        if (passAction.WasPressedThisFrame())
        {
            // Where you are facing: the stick direction if you're pushing, otherwise the way
            // the player is actually facing.
            Vector2 facing = move.sqrMagnitude > 0.01f ? move.normalized : activePlayer.FacingDirection;

            if (TryGetPassTarget(activePlayer, facing, out Vector2 passTarget))
            {
                soccerBall.TryPass(activePlayer, passTarget);
            }
            else
            {
                // Nobody in that direction: just pass it that way.
                soccerBall.TryKick(activePlayer, facing, false);
            }
        }

        // Shoot: full-power kick toward your aim direction.
        if (shootAction.WasPressedThisFrame())
        {
            soccerBall.TryKick(activePlayer, aim, true);
        }
    }

    // Aim the lunge: if an opponent is carrying the ball close by and you're not pushing
    // away from them, lunge straight at them. Otherwise lunge where you are pushing.
    private Vector2 GetTackleDirection(PlayerMovement tackler, Vector2 move, Vector2 aim)
    {
        if (soccerBall == null)
        {
            return aim;
        }

        PlayerMovement carrier = soccerBall.Holder;
        if (carrier == null || carrier.Side == tackler.Side)
        {
            return aim;
        }

        Vector2 toCarrier = carrier.Position + carrier.CurrentVelocity * 0.15f - tackler.Position;
        if (toCarrier.magnitude > tackleAssistRange || toCarrier.sqrMagnitude < 0.0001f)
        {
            return aim;
        }

        bool pushing = move.sqrMagnitude > 0.01f;
        if (!pushing || Vector2.Angle(aim, toCarrier) <= tackleAssistAngle)
        {
            return toCarrier.normalized;
        }

        return aim;
    }

    // Called by MatchManager after every goal so you start as the forward again.
    public void ResetSelection()
    {
        SelectPlayer(0);
    }

    // When a teammate takes the ball (usually your pass arriving), you take over that player.
    private void OnBallPossessed(PlayerMovement newHolder)
    {
        if (!autoSwitchOnReceive || !MatchManager.InputAllowed)
        {
            return;
        }

        int index = System.Array.IndexOf(players, newHolder);
        if (index < 0 || index == activePlayerIndex || index == goalkeeperIndex)
        {
            return;
        }

        SelectPlayer(index);
    }

    // Picks the teammate closest to where you are facing: the smallest angle off your facing
    // direction wins, with a small preference for nearer teammates and a penalty if an
    // opponent is standing in the passing lane.
    private bool TryGetPassTarget(PlayerMovement passer, Vector2 facing, out Vector2 target)
    {
        target = Vector2.zero;
        float bestScore = float.MaxValue;
        bool found = false;

        for (int i = 0; i < players.Length; i++)
        {
            PlayerMovement mate = players[i];
            if (mate == null || mate == passer)
            {
                continue;
            }

            // Lead the pass slightly so it arrives where a moving teammate is going.
            Vector2 point = mate.Position + mate.CurrentVelocity * 0.3f;
            point.x = Mathf.Clamp(point.x, -8.6f, 8.6f);
            point.y = Mathf.Clamp(point.y, -4.6f, 4.6f);

            Vector2 toMate = point - passer.Position;
            float distance = toMate.magnitude;
            if (distance < passMinDistance || distance > passMaxDistance)
            {
                continue;
            }

            float angle = Vector2.Angle(facing, toMate);
            if (angle > passConeAngle)
            {
                continue;
            }

            float score = angle + distance * passDistanceWeight;
            if (LaneBlocked(passer, passer.Position, point))
            {
                score += passBlockedPenalty;
            }

            if (score < bestScore)
            {
                bestScore = score;
                target = point;
                found = true;
            }
        }

        return found;
    }

    // True if an opponent is standing close to the line of the pass.
    private static bool LaneBlocked(PlayerMovement passer, Vector2 from, Vector2 to)
    {
        Vector2 line = to - from;
        float lengthSqr = line.sqrMagnitude;

        foreach (PlayerMovement other in PlayerMovement.All)
        {
            if (other == null || other.Side == passer.Side)
            {
                continue;
            }

            float t = lengthSqr > 0.0001f ? Mathf.Clamp01(Vector2.Dot(other.Position - from, line) / lengthSqr) : 0f;
            if (Vector2.Distance(other.Position, from + line * t) < 0.6f)
            {
                return true;
            }
        }

        return false;
    }

    // Switch to the teammate (not the goalkeeper) who is closest to the ball.
    // On defense that is usually whoever is nearest the opponent carrying it.
    private void SwitchPlayer()
    {
        if (soccerBall == null)
        {
            SelectPlayer((activePlayerIndex + 1) % players.Length);
            return;
        }

        int bestIndex = -1;
        float bestDistance = float.MaxValue;

        for (int i = 0; i < players.Length; i++)
        {
            if (i == activePlayerIndex || i == goalkeeperIndex)
            {
                continue;
            }

            float distance = Vector2.Distance(players[i].Position, soccerBall.Position);
            if (distance < bestDistance)
            {
                bestDistance = distance;
                bestIndex = i;
            }
        }

        if (bestIndex >= 0)
        {
            SelectPlayer(bestIndex);
        }
    }

    private void SelectPlayer(int newIndex)
    {
        if (newIndex < 0 || newIndex >= players.Length || players[newIndex] == null)
        {
            return;
        }

        activePlayerIndex = newIndex;

        for (int index = 0; index < players.Length; index++)
        {
            if (players[index] != null)
            {
                players[index].SetControlled(index == activePlayerIndex);
            }
        }
    }
}

