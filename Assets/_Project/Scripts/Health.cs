using System;
using System.Collections;
using UnityEngine;

public enum HitType { Head, Body, HeavyHead, Launch, HeavyBody, KnockDown }

[RequireComponent(typeof(CharacterController))]
public class Health : MonoBehaviour
{
    [SerializeField] float maxHealth = 50f;
    [SerializeField] float knockbackDecay = 20f;

    [Header("Look")]
    [SerializeField] Color enemyColor = new Color(0.85f, 0.2f, 0.2f);
    [SerializeField] float enemyColorAmount = 0.55f;   // how strongly the model is tinted red
    [SerializeField] float statusColorAmount = 0.75f;  // strength of the orange / yellow warning tints

    [Header("Hit Reaction")]
    [SerializeField] Color flashColor = Color.white;
    [SerializeField] float flashTime = 0.12f;
    [SerializeField] Vector3 squashScale = new Vector3(1.08f, 0.92f, 1.08f);
    [SerializeField] float squashTime = 0.15f;
    [SerializeField] float deathDelay = 2f;            // how long the body stays after dying
    [SerializeField] Transform visualRoot;             // the model (auto-detected if left empty)

    public bool IsDead { get; private set; }
    public bool IsDown { get; set; }                   // knocked down: can't be hit by normal attacks
    public bool DiedWhileDown { get; private set; }    // killed while lying on the ground (e.g. by a stomp)
    public HitType LastHitType { get; private set; }
    public event Action OnDamaged;   // fires on every hit, including the killing one
    public event Action OnDied;      // fires once, right after OnDamaged on the killing hit

    CharacterController controller;
    ModelTint tint;
    Transform visual;
    Vector3 baseScale;
    Color tintColor;
    float tintAmount;
    float current, flashTimer, squashTimer;
    Vector3 knockbackVelocity;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        current = maxHealth;

        Renderer[] renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (renderers.Length == 0) renderers = GetComponentsInChildren<MeshRenderer>();
        tint = new ModelTint(renderers);

        visual = visualRoot != null ? visualRoot : (transform.childCount > 0 ? transform.GetChild(0) : null);
        if (visual != null) baseScale = visual.localScale;

        ClearTint();
    }

    // Used by the AI for warning colors (orange / yellow)
    public void SetTint(Color c)
    {
        tintColor = c;
        tintAmount = statusColorAmount;
    }

    // Back to the normal enemy color
    public void ClearTint()
    {
        tintColor = enemyColor;
        tintAmount = enemyColorAmount;
    }

    // Would this much damage kill it? (lets the attacker pick the longer "kill" pause before it hits)
    public bool WouldDie(float amount) => !IsDead && current - amount <= 0f;

    // Returns true if this hit killed it.
    // reactionDelay (real seconds): the hit lands right away (damage, flash, squash, knockback), but the enemy
    // only reacts (hit animation, losing its attack, dying) once this pause is over. The attacker's hit-stop
    // freezes the game for the same time, so it reads as: impact, freeze, then the enemy reacts.
    public bool TakeDamage(float amount, Vector3 knockback, HitType hitType = HitType.Head, float reactionDelay = 0f)
    {
        if (IsDead) return false;

        bool wasDown = IsDown;
        current -= amount;
        knockbackVelocity = knockback;
        LastHitType = hitType;
        flashTimer = flashTime;
        squashTimer = squashTime;
        Debug.Log($"{name} took {amount} damage ({hitType}), {current} left");

        if (current <= 0f)
        {
            IsDead = true;
            DiedWhileDown = wasDown;
            StartCoroutine(DieRoutine());
        }

        if (reactionDelay > 0f) StartCoroutine(RaiseEventsAfter(reactionDelay, hitType));
        else RaiseEvents();
        return IsDead;
    }

    void RaiseEvents()
    {
        OnDamaged?.Invoke();
        if (IsDead) OnDied?.Invoke();
    }

    IEnumerator RaiseEventsAfter(float delay, HitType hitType)
    {
        yield return new WaitForSecondsRealtime(delay);
        LastHitType = hitType;
        RaiseEvents();
    }

    IEnumerator DieRoutine()
    {
        yield return new WaitForSeconds(0.4f);  // let the final knockback play out
        controller.enabled = false;             // corpses shouldn't block anyone
        yield return new WaitForSeconds(Mathf.Max(0f, deathDelay - 0.4f));
        Destroy(gameObject);
    }

    void Update()
    {
        // Unscaled time so the flash and squash stay visible during hit-stop
        float flashAmount = 0f;
        if (flashTimer > 0f)
        {
            flashTimer -= Time.unscaledDeltaTime;
            flashAmount = Mathf.Max(flashTimer, 0f) / flashTime;
        }
        tint.Apply(tintColor, tintAmount, flashColor, flashAmount);

        if (visual != null)
        {
            squashTimer = Mathf.Max(squashTimer - Time.unscaledDeltaTime, 0f);
            float s = squashTimer / squashTime;
            visual.localScale = Vector3.Lerp(baseScale, Vector3.Scale(baseScale, squashScale), s * s);
        }

        knockbackVelocity = Vector3.MoveTowards(knockbackVelocity, Vector3.zero, knockbackDecay * Time.deltaTime);
        if (controller.enabled) controller.SimpleMove(knockbackVelocity);
    }
}