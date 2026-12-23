using UnityEngine;

[RequireComponent(typeof(Health))]
public class EnemyAnimator : MonoBehaviour
{
    [SerializeField] Animator animator;

    [Header("Lying-down reactions (Animator state names). A missing state falls back to the normal fall.")]
    [SerializeField] string sweepReactionState = "HitSweep";   // played when a leg sweep knocks the enemy down
    [SerializeField] string stompReactionState = "HitStomp";   // played each time a stomp lands on the downed enemy

    static readonly int MoveXHash = Animator.StringToHash("MoveX");
    static readonly int MoveZHash = Animator.StringToHash("MoveZ");
    static readonly int AttackHash = Animator.StringToHash("Attack");
    static readonly int HitHeadHash = Animator.StringToHash("Hit");   // the original Hit trigger is the head hit
    static readonly int HitBodyHash = Animator.StringToHash("HitBody");
    static readonly int HitHeavyHash = Animator.StringToHash("HitHeavy");
    static readonly int LaunchHash = Animator.StringToHash("Launch");
    static readonly int RecoverHash = Animator.StringToHash("Recover");
    static readonly int GetUpHash = Animator.StringToHash("GetUp");
    static readonly int DieHash = Animator.StringToHash("Die");

    static readonly int[] AllTriggers =
    {
        AttackHash, HitHeadHash, HitBodyHash, HitHeavyHash, LaunchHash, RecoverHash, GetUpHash
    };

    Health health;
    Vector3 lastPosition;
    bool warnedSweep, warnedStomp;

    void Awake()
    {
        health = GetComponent<Health>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator == null) Debug.LogWarning("EnemyAnimator: no Animator found on the model.");
    }

    void OnEnable()
    {
        lastPosition = transform.position;
        health.OnDied += HandleDied;
    }

    void OnDisable()
    {
        health.OnDied -= HandleDied;
    }

    void Update()
    {
        if (animator == null || health.IsDead) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Speed from how far we actually moved since last frame
        Vector3 v = (transform.position - lastPosition) / dt;
        lastPosition = transform.position;
        v.y = 0f;

        // Relative to facing: x = sideways (right is positive), z = forward
        Vector3 local = transform.InverseTransformDirection(v);
        animator.SetFloat(MoveXHash, local.x, 0.1f, dt);
        animator.SetFloat(MoveZHash, local.z, 0.1f, dt);
    }

    // True while the Animator is playing the state with this name (e.g. "GetUp")
    public bool IsInState(string stateName) =>
        animator != null && animator.GetCurrentAnimatorStateInfo(0).IsName(stateName);

    // How far through the current state we are (0 = start, 1 = end)
    public float CurrentStateProgress =>
        animator != null ? animator.GetCurrentAnimatorStateInfo(0).normalizedTime : 0f;

    // HasState needs the full path hash ("Base Layer.StateName"), not just the short name
    bool HasStateNamed(string stateName)
    {
        int fullPathHash = Animator.StringToHash(animator.GetLayerName(0) + "." + stateName);
        return animator.HasState(0, fullPathHash);
    }

    // Plays a state directly by name (no Animator arrows needed). Returns false if the state doesn't exist.
    public bool PlayState(string stateName, float fade)
    {
        if (animator == null) return false;
        if (!HasStateNamed(stateName))
        {
            Debug.LogWarning($"EnemyAnimator: no state named '{stateName}' in the Animator Controller.");
            return false;
        }

        ClearTriggers();
        animator.CrossFadeInFixedTime(stateName, fade);
        return true;
    }

    // Blend back to movement after something that was played by name
    public void EndReaction()
    {
        if (animator == null) return;
        if (animator.GetCurrentAnimatorStateInfo(0).IsName("Locomotion")) return;
        animator.CrossFadeInFixedTime("Locomotion", 0.15f);
    }

    public void PlayAttack()
    {
        if (animator == null) return;
        ClearTriggers();
        animator.SetTrigger(AttackHash);
    }

    public void PlayReaction(HitType type)
    {
        if (animator == null) return;
        ClearTriggers();

        switch (type)
        {
            case HitType.Body:
                animator.SetTrigger(HitBodyHash);
                break;

            case HitType.HeavyBody:
                if (!HasStateNamed("HitBodyHeavy"))
                {
                    Debug.LogWarning("EnemyAnimator: no state named 'HitBodyHeavy', using the normal body hit instead.");
                    animator.SetTrigger(HitBodyHash);
                }
                else
                {
                    animator.CrossFadeInFixedTime("HitBodyHeavy", 0.05f);
                }
                break;

            case HitType.HeavyHead:
                animator.SetTrigger(HitHeavyHash);
                break;

            case HitType.KnockDown:
                // Leg sweep: its own fall if the Animator has one, otherwise the normal fall
                if (HasStateNamed(sweepReactionState))
                {
                    animator.CrossFadeInFixedTime(sweepReactionState, 0.05f);
                }
                else
                {
                    if (!warnedSweep)
                    {
                        warnedSweep = true;
                        Debug.LogWarning($"EnemyAnimator: no state named '{sweepReactionState}', using the normal fall for the leg sweep.");
                    }
                    animator.SetTrigger(LaunchHash);
                }
                break;

            case HitType.Launch:
                animator.SetTrigger(LaunchHash);
                break;

            default:
                animator.SetTrigger(HitHeadHash);
                break;
        }
    }

    // A stomp landed on the downed enemy: play the reaction from the start (again, if it was already playing)
    public void PlayStompReaction()
    {
        if (animator == null) return;

        if (!HasStateNamed(stompReactionState))
        {
            if (!warnedStomp)
            {
                warnedStomp = true;
                Debug.LogWarning($"EnemyAnimator: no state named '{stompReactionState}', so the stomp has no reaction animation.");
            }
            return;
        }

        ClearTriggers();
        animator.CrossFadeInFixedTime(stompReactionState, 0.05f, 0, 0f);
    }

    // True while the stomp reaction is still playing, so the enemy doesn't get up in the middle of it
    public bool IsPlayingStompReaction
    {
        get
        {
            if (animator == null) return false;
            AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
            return info.IsName(stompReactionState) && info.normalizedTime < 0.95f;
        }
    }

    public void PlayRecover()
    {
        if (animator != null) animator.SetTrigger(RecoverHash);
    }

    // Plays the get-up by name, so it works from any lying pose (the fall, the sweep, a stomp reaction, ...)
    public void PlayGetUp()
    {
        if (animator == null) return;

        if (HasStateNamed("GetUp"))
        {
            ClearTriggers();
            animator.CrossFadeInFixedTime("GetUp", 0.2f);
        }
        else
        {
            Debug.LogWarning("EnemyAnimator: no state named 'GetUp' in the Animator Controller.");
            animator.SetTrigger(GetUpHash);
        }
    }

    void ClearTriggers()
    {
        foreach (int t in AllTriggers) animator.ResetTrigger(t);
    }

    void HandleDied()
    {
        if (animator == null) return;
        if (health.DiedWhileDown) return;   // killed while lying down (a stomp): stay on the ground

        ClearTriggers();
        animator.SetTrigger(DieHash);
    }
}