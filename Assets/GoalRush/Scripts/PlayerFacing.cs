using UnityEngine;

// Makes each player look toward the ball. The sprites are single front-facing pictures, so
// "facing" means flipping the picture left or right toward the ball (a small dead zone stops
// it flickering when the ball is straight above or below).
//
// Add to the root of the Player prefab, next to PlayerMovement and PlayerAnimator.
// It only touches the sprite's Flip X, so it can't fight PlayerAnimator's bounce and lean.
[RequireComponent(typeof(PlayerMovement))]
public class PlayerFacing : MonoBehaviour
{
    [Tooltip("Tick this if your downloaded sprite faces RIGHT as it comes. Untick it if it faces LEFT.")]
    [SerializeField] private bool spriteFacesRight = true;
    [Tooltip("The ball must be this far left or right of the player before the sprite flips.")]
    [SerializeField] private float flipDeadZone = 0.25f;

    private PlayerMovement movement;
    private SpriteRenderer spriteRenderer;
    private bool facingRight;

    private void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        facingRight = movement.StartPosition.x <= 0f; // kickoff: face the opponent's half
    }

    private void Start()
    {
        // PlayerAnimator builds a child called "Visual" in Awake, so look for it here.
        Transform visual = transform.Find("Visual");
        if (visual != null)
        {
            spriteRenderer = visual.GetComponent<SpriteRenderer>();
        }

        if (spriteRenderer == null)
        {
            spriteRenderer = GetComponent<SpriteRenderer>();
        }

        if (spriteRenderer == null)
        {
            Debug.LogWarning("PlayerFacing on " + name + ": no SpriteRenderer found.", this);
            enabled = false;
        }
    }

    private void LateUpdate()
    {
        SoccerBall ball = SoccerBall.Instance;
        if (ball != null)
        {
            float dx = ball.Position.x - movement.Position.x;
            if (dx > flipDeadZone) facingRight = true;
            else if (dx < -flipDeadZone) facingRight = false;
        }

        spriteRenderer.flipX = spriteFacesRight ? !facingRight : facingRight;
    }
}
