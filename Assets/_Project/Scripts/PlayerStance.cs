using UnityEngine;
using UnityEngine.InputSystem;

// Tracks whether the player is standing or in battle stance.
//  - The attack and kick buttons (or getting hurt) enter battle stance.
//  - The stomp buttons (A, E) and the counter buttons (B, K, right mouse) don't: a stomp enters stance itself, A is
//    also the jump button out of battle, and B is the interact button out of battle. The counter only works in stance,
//    and pressing it keeps the stance alive.
//  - Running (RT / Left Shift, handled in PlayerMovement), dying, or going a few seconds
//    without a combat action leaves it.
[RequireComponent(typeof(PlayerHealth))]
public class PlayerStance : MonoBehaviour
{
    [SerializeField] float stanceTimeout = 6f;  // seconds without a combat action before dropping back to standing

    public bool InBattle { get; private set; }

    InputAction combatAction;     // attack and kick: pulls you into stance
    InputAction counterAction;    // counter: never starts a stance, only keeps one going
    PlayerHealth health;
    PlayerMovement movement;
    float idleTimer;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();
        movement = GetComponent<PlayerMovement>();

        // Attack and kick pull you into stance
        combatAction = new InputAction("AnyCombat", InputActionType.Button);
        combatAction.AddBinding("<Mouse>/leftButton");
        combatAction.AddBinding("<Keyboard>/j");
        combatAction.AddBinding("<Gamepad>/buttonWest");
        combatAction.AddBinding("<Keyboard>/l");
        combatAction.AddBinding("<Gamepad>/buttonNorth");

        // Counter: the same buttons as PlayerCombat's counter
        counterAction = new InputAction("CounterKeepAlive", InputActionType.Button);
        counterAction.AddBinding("<Mouse>/rightButton");
        counterAction.AddBinding("<Keyboard>/k");
        counterAction.AddBinding("<Gamepad>/buttonEast");
    }

    void OnEnable()
    {
        combatAction.Enable();
        counterAction.Enable();
        health.OnDamaged += OnHurt;
        health.OnKnockedDown += OnKnockedDown;
    }

    void OnDisable()
    {
        combatAction.Disable();
        counterAction.Disable();
        health.OnDamaged -= OnHurt;
        health.OnKnockedDown -= OnKnockedDown;
    }

    void OnHurt() => SetBattle(true);
    void OnKnockedDown(Vector3 knockback) => SetBattle(true);

    void Update()
    {
        if (health.IsDead)
        {
            SetBattle(false);
            return;
        }

        // (no attacking in mid-air, so no stance either)
        if (combatAction.WasPressedThisFrame() && !(movement != null && movement.IsAirborne))
        {
            SetBattle(true);
            idleTimer = 0f;
        }

        // Countering keeps the stance going, but never starts one
        if (InBattle && counterAction.WasPressedThisFrame())
            idleTimer = 0f;

        if (InBattle)
        {
            idleTimer += Time.deltaTime;
            if (idleTimer >= stanceTimeout) SetBattle(false);
        }
    }

    public void NotifyAction() => idleTimer = 0f;

    public void SetBattle(bool value)
    {
        idleTimer = 0f;
        InBattle = value;
    }
}
