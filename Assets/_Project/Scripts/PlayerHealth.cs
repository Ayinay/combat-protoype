using System;
using System.Collections;
using UnityEngine;

[RequireComponent(typeof(CharacterController), typeof(PlayerMovement))]
public class PlayerHealth : MonoBehaviour
{
    [SerializeField] float maxHealth = 100f;
    [SerializeField] Color flashColor = Color.red;
    [SerializeField] Color invincibleTint = new Color(0.5f, 0.9f, 1f);
    [SerializeField] float invincibleTintAmount = 0.6f;
    [SerializeField] float flashTime = 0.2f;
    [SerializeField] float respawnDelay = 2.5f;
    [SerializeField] float respawnGrace = 1f;     // invincible for this long after respawning

    public bool IsDead { get; private set; }
    public bool IsInvincible => manualInvincible || Time.time < graceUntil;

    public event Action OnDamaged;                // took a hit but stayed on their feet
    public event Action<Vector3> OnKnockedDown;   // took a hit that knocks the player down (carries the knockback)
    public event Action OnDied;
    public event Action OnRespawned;

    CharacterController controller;
    PlayerMovement movement;
    ModelTint tint;
    Vector3 startPosition;
    float current, flashTimer, graceUntil;
    bool manualInvincible;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        movement = GetComponent<PlayerMovement>();
        startPosition = transform.position;
        current = maxHealth;

        Renderer[] renderers = GetComponentsInChildren<SkinnedMeshRenderer>();
        if (renderers.Length == 0) renderers = GetComponentsInChildren<MeshRenderer>();
        tint = new ModelTint(renderers);
    }

    // Invincible until switched off (used by counters and knockdowns)
    public void SetInvincible(bool value) => manualInvincible = value;

    // Invincible for a short time, on top of anything else
    public void GrantGrace(float seconds) => graceUntil = Mathf.Max(graceUntil, Time.time + seconds);

    public void TakeDamage(float amount, Vector3 knockback = default, bool knockDown = false)
    {
        if (IsDead || IsInvincible) return;

        current -= amount;
        flashTimer = flashTime;
        Debug.Log($"Player took {amount} damage, {current} left");

        if (CameraFollow.Instance != null)
            CameraFollow.Instance.Shake(0.25f, 0.2f);

        if (current <= 0f)
        {
            IsDead = true;
            OnDied?.Invoke();
            StartCoroutine(Respawn());
        }
        else if (knockDown)
        {
            OnKnockedDown?.Invoke(knockback);
        }
        else
        {
            OnDamaged?.Invoke();
        }
    }

    IEnumerator Respawn()
    {
        movement.CanMove = false;
        yield return new WaitForSeconds(respawnDelay);

        controller.enabled = false; // must be off to teleport a CharacterController
        transform.position = startPosition;
        controller.enabled = true;

        current = maxHealth;
        IsDead = false;
        manualInvincible = false;
        GrantGrace(respawnGrace);
        movement.CanMove = true;
        OnRespawned?.Invoke();
    }

    void Update()
    {
        float flashAmount = 0f;
        if (flashTimer > 0f)
        {
            flashTimer -= Time.unscaledDeltaTime;
            flashAmount = Mathf.Max(flashTimer, 0f) / flashTime;
        }

        tint.Apply(invincibleTint, IsInvincible ? invincibleTintAmount : 0f, flashColor, flashAmount);
    }

    // Quick placeholder HP display
    void OnGUI()
    {
        GUI.Label(new Rect(10, 10, 200, 30), "HP: " + Mathf.Max(0, Mathf.CeilToInt(current)));
    }
}