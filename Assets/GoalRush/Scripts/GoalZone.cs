using UnityEngine;

// Attach to each goal's trigger box (BoxCollider2D with Is Trigger ON).
//   Left goal  -> Scoring Team = Red   (Blue defends the left goal)
//   Right goal -> Scoring Team = Blue  (Red defends the right goal)
[RequireComponent(typeof(Collider2D))]
public class GoalZone : MonoBehaviour
{
    [Tooltip("Which team gets the point when the ball enters THIS goal.")]
    [SerializeField] private TeamSide scoringTeam = TeamSide.Blue;

    private void Reset()
    {
        GetComponent<Collider2D>().isTrigger = true;
    }

    private void OnTriggerEnter2D(Collider2D other)
    {
        if (other.GetComponentInParent<SoccerBall>() == null)
        {
            return;
        }

        if (MatchManager.Instance != null)
        {
            MatchManager.Instance.GoalScored(scoringTeam);
        }
        else
        {
            Debug.Log($"GOAL for {scoringTeam}! (No MatchManager in the scene yet.)");
        }
    }
}
