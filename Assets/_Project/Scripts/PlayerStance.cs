using System;
using UnityEngine;
using UnityEngine.InputSystem;

// Tracks whether the player is standing or in battle stance.
[RequireComponent(typeof(PlayerMovement), typeof(PlayerHealth))]
public class PlayerStance : MonoBehaviour
{
    [SerializeField] float stanceTimeout = 6f;  // seconds without a combat action before dropping back to standing

    public bool InBattle { get; private set; }
    public event Action<bool> OnEntered;        // true = play the transition clip (button toggle), false = just blend

    InputAction toggleAction, combatAction;
    PlayerMovement movement;
    PlayerHealth health;
    float idleTimer;

    void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        health = GetComponent<PlayerHealth>();

        toggleAction = new InputAction("Stance", InputActionType.Button);
        toggleAction.AddBinding("<Gamepad>/rightStickPress");
        toggleAction.AddBinding("<Keyboard>/v");

        // Any combat button pulls you into stance
        combatAction = new InputAction("AnyCombat", InputActionType.Button);
        combatAction.AddBinding("<Mouse>/leftButton");
        combatAction.AddBinding("<Keyboard>/j");
        combatAction.AddBinding("<Gamepad>/buttonWest");
        combatAction.AddBinding("<Keyboard>/l");
        combatAction.AddBinding("<Gamepad>/buttonNorth");
        combatAction.AddBinding("<Mouse>/rightButton");
        combatAction.AddBinding("<Keyboard>/k");
        combatAction.AddBinding("<Gamepad>/buttonEast");
        combatAction.AddBinding("<Keyboard>/e");
        combatAction.AddBinding("<Gamepad>/buttonSouth");
    }

    void OnEnable()
    {
        toggleAction.Enable();
        combatAction.Enable();
        health.OnDamaged += OnHurt;
        health.OnKnockedDown += OnKnockedDown;
    }

    void OnDisable()
    {
        toggleAction.Disable();
        combatAction.Disable();
        health.OnDamaged -= OnHurt;
        health.OnKnockedDown -= OnKnockedDown;
    }

    void OnHurt() => SetBattle(true, false);
    void OnKnockedDown(Vector3 knockback) => SetBattle(true, false);

    void Update()
    {
        if (health.IsDead)
        {
            SetBattle(false, false);
            return;
        }

        if (combatAction.WasPressedThisFrame())
        {
            SetBattle(true, false);
            idleTimer = 0f;
        }
        else if (toggleAction.WasPressedThisFrame() && movement.CanMove)
        {
            SetBattle(!InBattle, true);
        }

        if (InBattle)
        {
            idleTimer += Time.deltaTime;
            if (idleTimer >= stanceTimeout) SetBattle(false, false);
        }
    }

    public void NotifyAction() => idleTimer = 0f;

    public void SetBattle(bool value, bool playTransition)
    {
        idleTimer = 0f;
        if (InBattle == value) return;

        InBattle = value;
        if (value) OnEntered?.Invoke(playTransition);
    }
}