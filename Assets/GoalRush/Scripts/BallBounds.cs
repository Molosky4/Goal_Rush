using UnityEngine;

// Safety net so the ball ALWAYS bounces off the touchlines and end lines, even if a wall
// collider is missing or misplaced. Add to the Ball. It matches the wall layout in the guide
// (Step 5): touchlines at y = +-5, end lines at x = +-9, goal mouth +-1.2 high, net back at 9.8.
// If your walls already work, the two never fight: the script only acts when the ball is
// already past the line and still heading outward.
[RequireComponent(typeof(Rigidbody2D))]
public class BallBounds : MonoBehaviour
{
    [Header("Playing area (inner edge of the walls)")]
    [SerializeField] private Vector2 playArea = new Vector2(9f, 5f);
    [SerializeField] private float goalHalfHeight = 1.2f;
    [SerializeField] private float netBackX = 9.8f;
    [SerializeField] private float ballRadius = 0.18f;

    [Header("Bounce")]
    [Tooltip("1 = keeps all its speed, 0 = dead stop.")]
    [SerializeField, Range(0.2f, 1f)] private float bounciness = 0.75f;

    private Rigidbody2D rb;

    private void Awake()
    {
        rb = GetComponent<Rigidbody2D>();
    }

    private void FixedUpdate()
    {
        // A carried ball is Kinematic and is already kept in bounds by SoccerBall.
        if (rb.bodyType != RigidbodyType2D.Dynamic)
        {
            return;
        }

        Vector2 position = rb.position;
        Vector2 velocity = rb.linearVelocity;
        bool changed = false;

        // Touchlines (top and bottom).
        float limitY = playArea.y - ballRadius;
        if (Mathf.Abs(position.y) > limitY)
        {
            float sign = Mathf.Sign(position.y);
            position.y = sign * limitY;
            if (Mathf.Sign(velocity.y) == sign)
            {
                velocity.y = -velocity.y * bounciness;
            }
            changed = true;
        }

        // End lines (left and right) and the back of the net.
        float ax = Mathf.Abs(position.x);
        float ay = Mathf.Abs(position.y);
        float signX = Mathf.Sign(position.x);
        float netLimit = netBackX - ballRadius;
        float lineLimit = playArea.x - ballRadius;

        if (ax > netLimit)
        {
            position.x = signX * netLimit;
            if (Mathf.Sign(velocity.x) == signX) velocity.x = -velocity.x * bounciness;
            changed = true;
        }
        else if (ax > lineLimit && ax < playArea.x + 0.4f && ay > goalHalfHeight - ballRadius * 0.5f)
        {
            // Past the end line beside the goal mouth: bounce back into play.
            position.x = signX * lineLimit;
            if (Mathf.Sign(velocity.x) == signX) velocity.x = -velocity.x * bounciness;
            changed = true;
        }

        if (changed)
        {
            rb.position = position;
            rb.linearVelocity = velocity;
        }
    }
}
