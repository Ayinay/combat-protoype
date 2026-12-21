using UnityEngine;

// Lets chosen animation states move the enemy, so feet stay planted instead of sliding.
[RequireComponent(typeof(Animator))]
public class EnemyRootMotion : MonoBehaviour
{
    [SerializeField] string[] rootMotionStates = { "GetUp" };  // Animator state names that may move the enemy

    Animator animator;
    CharacterController controller;

    void Awake()
    {
        animator = GetComponent<Animator>();
        controller = GetComponentInParent<CharacterController>();
    }

    // Unity calls this instead of applying root motion itself
    void OnAnimatorMove()
    {
        if (controller == null || !controller.enabled) return;
        if (!InRootMotionState()) return;

        Vector3 delta = animator.deltaPosition;
        delta.y = 0f;
        controller.Move(delta);
    }

    bool InRootMotionState()
    {
        AnimatorStateInfo current = animator.GetCurrentAnimatorStateInfo(0);
        bool inTransition = animator.IsInTransition(0);
        AnimatorStateInfo next = animator.GetNextAnimatorStateInfo(0);

        foreach (string s in rootMotionStates)
        {
            if (current.IsName(s) || (inTransition && next.IsName(s))) return true;
        }
        return false;
    }
}