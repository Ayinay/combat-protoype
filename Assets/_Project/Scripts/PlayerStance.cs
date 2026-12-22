using UnityEngine;
using UnityEngine.InputSystem;

// Tracks whether the player is standing or in battle stance.
//  - Any combat button (or getting hurt) enters battle stance.
//  - Running (RT / Left Shift, handled in PlayerMovement), dying, or going a few seconds
//    without a combat action leaves it.
[RequireComponent(typeof(PlayerHealth))]
public class PlayerStance : MonoBehaviour
{
    [SerializeField] float stanceTimeout = 6f;  // seconds without a combat action before dropping back to standing

    public bool InBattle { get; private set; }

    InputAction combatAction;
    PlayerHealth health;
    float idleTimer;

    void Awake()
    {
        health = GetComponent<PlayerHealth>();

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
        combatAction.Enable();
        health.OnDamaged += OnHurt;
        health.OnKnockedDown += OnKnockedDown;
    }

    void OnDisable()
    {
        combatAction.Disable();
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

        if (combatAction.WasPressedThisFrame())
        {
            SetBattle(true);
            idleTimer = 0f;
        }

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
