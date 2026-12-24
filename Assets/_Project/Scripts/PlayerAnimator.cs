using UnityEngine;

[RequireComponent(typeof(PlayerHealth))]
public class PlayerAnimator : MonoBehaviour
{
    [SerializeField] Animator animator;

    static readonly int SpeedHash = Animator.StringToHash("Speed");
    static readonly int MoveXHash = Animator.StringToHash("MoveX");
    static readonly int MoveZHash = Animator.StringToHash("MoveZ");
    static readonly int StanceHash = Animator.StringToHash("Stance");
    static readonly int DodgeHash = Animator.StringToHash("Dodge");
    static readonly int CounterHash = Animator.StringToHash("Counter");
    static readonly int HitHash = Animator.StringToHash("Hit");
    static readonly int DieHash = Animator.StringToHash("Die");
    static readonly int RespawnHash = Animator.StringToHash("Respawn");

    PlayerHealth health;
    PlayerStance stance;
    Vector3 lastPosition;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        stance = GetComponent<PlayerStance>();
        if (animator == null) animator = GetComponentInChildren<Animator>();
        if (animator == null) Debug.LogWarning("PlayerAnimator: no Animator found on the model.");
    }

    void OnEnable()
    {
        lastPosition = transform.position;
        health.OnDied += HandleDied;
        health.OnRespawned += HandleRespawned;
    }

    void OnDisable()
    {
        health.OnDied -= HandleDied;
        health.OnRespawned -= HandleRespawned;
    }

    void Update()
    {
        if (animator == null) return;

        float dt = Time.deltaTime;
        if (dt <= 0f) return;

        // Velocity from how far we actually moved (ignore teleports like respawning)
        Vector3 v = (transform.position - lastPosition) / dt;
        lastPosition = transform.position;
        v.y = 0f;
        if (v.sqrMagnitude > 900f) v = Vector3.zero;

        Vector3 local = transform.InverseTransformDirection(v);
        float planarSpeed = v.magnitude;

        animator.SetFloat(SpeedHash, planarSpeed, 0.08f, dt);
        animator.SetFloat(MoveXHash, local.x, 0.08f, dt);   // sideways (right is positive)
        animator.SetFloat(MoveZHash, local.z, 0.08f, dt);   // forward
        animator.SetFloat(StanceHash, stance != null && stance.InBattle ? 1f : 0f, 0.15f, dt);
    }

    // HasState needs the full path hash ("Base Layer.StateName"), not just the short name
    bool HasStateNamed(string stateName)
    {
        int fullPathHash = Animator.StringToHash(animator.GetLayerName(0) + "." + stateName);
        return animator.HasState(0, fullPathHash);
    }

    // Plays a combo move by the name of its Animator state. "chained" = following straight on from another move.
    public void PlayMove(string state, bool chained)
    {
        if (animator == null) return;
        if (!HasStateNamed(state))
        {
            Debug.LogWarning($"PlayerAnimator: no state named '{state}' in the Animator Controller.");
            return;
        }

        ResetActionTriggers();
        animator.CrossFadeInFixedTime(state, chained ? 0.05f : 0.12f);
    }

    // Plays any state by name (jumping, crouching, ...), warning if the Animator doesn't have it
    public void PlayState(string state, float fade = 0.1f)
    {
        if (animator == null) return;
        if (!HasStateNamed(state))
        {
            Debug.LogWarning($"PlayerAnimator: no state named '{state}' in the Animator Controller.");
            return;
        }

        ResetActionTriggers();
        animator.CrossFadeInFixedTime(state, fade);
    }

    // Is this the state currently playing?
    public bool IsInState(string state)
    {
        return animator != null && animator.GetCurrentAnimatorStateInfo(0).IsName(state);
    }

    // Is this state playing and still short of "upTo" (0 to 1) of its length?
    public bool IsPlaying(string state, float upTo = 0.9f)
    {
        if (animator == null) return false;
        AnimatorStateInfo info = animator.GetCurrentAnimatorStateInfo(0);
        return info.IsName(state) && info.normalizedTime < upTo;
    }

    // The combo is over: blend back to movement (unless we're already there)
    public void EndMove()
    {
        if (animator == null) return;
        if (animator.GetCurrentAnimatorStateInfo(0).IsName("Locomotion")) return;
        animator.CrossFadeInFixedTime("Locomotion", 0.15f);
    }

    public void PlayDodge() => Fire(DodgeHash);
    public void PlayCounter() => Fire(CounterHash);
    public void PlayHit() => Fire(HitHash);

    void Fire(int trigger)
    {
        if (animator == null) return;
        ResetActionTriggers();
        animator.SetTrigger(trigger);
    }

    void ResetActionTriggers()
    {
        animator.ResetTrigger(DodgeHash);
        animator.ResetTrigger(CounterHash);
        animator.ResetTrigger(HitHash);
    }

    void HandleDied()
    {
        if (animator == null) return;
        ResetActionTriggers();
        animator.SetTrigger(DieHash);
    }

    void HandleRespawned()
    {
        if (animator != null) animator.SetTrigger(RespawnHash);
    }
}