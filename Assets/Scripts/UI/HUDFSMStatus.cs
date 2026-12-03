using EnemyAI;
using UnityEngine;
using UnityEngine.UI;

public class HUDFSMStatus : MonoBehaviour
{
    private static readonly string[] DefaultPeacefulStates = { "PatrolState", "PassivePatrolState", "FollowPlayerState", "WaitState" };

    [Tooltip("Names of states considered peaceful. All other assigned states indicate combat.")]
    [SerializeField] private string[] statusNameOfState = { "PatrolState", "PassivePatrolState", "FollowPlayerState", "WaitState" };
    [SerializeField] private StateController focusedStateController;
    [SerializeField] private Image iconOfCombat;
    [SerializeField, Min(0.01f)] private float duration = 1f;
    private float elapsedTime;
    private bool isOnCombat;
    private HealthManager focusedHealth;
    private bool wasDead;

    public bool IsOnCombat => isOnCombat;

    public void SetStateController(StateController sc)
    {
        if (focusedStateController == sc) return;
        Unsubscribe();
        focusedStateController = sc;
        if (isActiveAndEnabled) SubscribeAndRefresh();
    }

    private void OnEnable()
    {
        SubscribeAndRefresh();
    }

    private void SubscribeAndRefresh()
    {
        focusedHealth = focusedStateController != null
            ? focusedStateController.GetComponent<HealthManager>() : null;
        if (focusedStateController != null)
            focusedStateController.StateChanged += CheckStatus;
        CheckStatus(focusedStateController != null ? focusedStateController.currentState : null);
    }

    private void Unsubscribe()
    {
        if (focusedStateController != null)
            focusedStateController.StateChanged -= CheckStatus;
    }

    private void OnDisable()
    {
        Unsubscribe();
        isOnCombat = false;
        elapsedTime = 0f;
        SetIconVisible(false);
    }

    // Refresh on binding, state changes, and death/revival transitions.
    private void CheckStatus(State state)
    {
        wasDead = IsTargetDead();
        bool combat = state != null && !wasDead;
        if (combat)
        {
            // Existing prefab stores an empty array; use the standard peaceful states.
            string[] peacefulStates = statusNameOfState != null && statusNameOfState.Length > 0
                ? statusNameOfState : DefaultPeacefulStates;
            foreach (string peacefulState in peacefulStates)
            {
                if (state.name == peacefulState)
                {
                    combat = false;
                    break;
                }
            }
        }
        if (isOnCombat != combat) elapsedTime = 0f;
        isOnCombat = combat;
        SetIconVisible(isOnCombat && elapsedTime < Mathf.Max(0.01f, duration) * 0.5f);
    }

    private void Update()
    {
        if (wasDead != IsTargetDead())
            CheckStatus(focusedStateController != null ? focusedStateController.currentState : null);
        if (!isOnCombat) return;
        if (focusedStateController == null)
        {
            isOnCombat = false;
            SetIconVisible(false);
            return;
        }
        float period = Mathf.Max(0.01f, duration);
        elapsedTime = Mathf.Repeat(elapsedTime + Time.deltaTime, period);
        SetIconVisible(elapsedTime < period * 0.5f);
    }

    private bool IsTargetDead()
    {
        if (focusedHealth == null) return false;
        if (focusedHealth.dead) return true;
        if (focusedHealth is AllyHealthManager ally) return ally.health <= 0f;
        if (focusedHealth is PlayerHealth player) return player.health <= 0f;
        if (focusedHealth is EnemyHealth enemy) return enemy.health <= 0f;
        return false;
    }

    private void SetIconVisible(bool visible)
    {
        // Keep the component running even if it is attached to the icon itself.
        if (iconOfCombat != null) iconOfCombat.enabled = visible;
    }
}
