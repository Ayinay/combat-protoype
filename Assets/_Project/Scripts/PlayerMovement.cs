using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(CharacterController))]
public class PlayerMovement : MonoBehaviour
{
    [Header("Standing")]
    [SerializeField] float walkSpeed = 1.8f;      // full stick tilt walks at this speed
    [SerializeField] float runSpeed = 6f;         // while RT (or Left Shift) is held
    [SerializeField] float acceleration = 25f;
    [SerializeField] float deceleration = 40f;

    [Header("Battle Stance")]
    [SerializeField] float battleStepSpeed = 2.4f;
    [SerializeField] float focusRange = 10f;             // how far away an enemy can be and still be faced
    [SerializeField] float postActionFacingHold = 0.4f;  // after an attack, keep your facing this long before turning to an enemy

    [Header("General")]
    [SerializeField] float turnSpeed = 720f;
    [SerializeField] float gravity = -20f;

    public bool CanMove { get; set; } = true;
    public Vector3 InputDirection { get; private set; }   // camera-relative, ignores CanMove

    CharacterController controller;
    PlayerStance stance;
    InputAction moveAction, runAction;
    Transform cam;
    float verticalVelocity;
    float currentSpeed;
    Vector3 moveDir = Vector3.forward;
    Transform autoFocus;
    float focusTimer;
    bool wasCanMove = true;
    float holdFacingUntil;

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        stance = GetComponent<PlayerStance>();
        cam = Camera.main.transform;

        if (stance == null)
            Debug.LogWarning("PlayerMovement: add a PlayerStance component to the Player to use battle stance.");

        moveAction = new InputAction("Move", InputActionType.Value);
        moveAction.AddCompositeBinding("2DVector")
            .With("Up", "<Keyboard>/w")
            .With("Down", "<Keyboard>/s")
            .With("Left", "<Keyboard>/a")
            .With("Right", "<Keyboard>/d");
        moveAction.AddBinding("<Gamepad>/leftStick");

        runAction = new InputAction("Run", InputActionType.Button);
        runAction.AddBinding("<Gamepad>/rightTrigger");
        runAction.AddBinding("<Keyboard>/leftShift");
    }

    void OnEnable()
    {
        moveAction.Enable();
        runAction.Enable();
    }

    void OnDisable()
    {
        moveAction.Disable();
        runAction.Disable();
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Vector2 input = moveAction.ReadValue<Vector2>();

        Vector3 camForward = cam.forward; camForward.y = 0f; camForward.Normalize();
        Vector3 camRight = cam.right; camRight.y = 0f; camRight.Normalize();
        Vector3 wish = Vector3.ClampMagnitude(camForward * input.y + camRight * input.x, 1f);

        InputDirection = wish;  // what the player is pressing, even while an action locks movement

        // When an action (attack, counter, ...) ends, keep the current facing for a moment
        if (CanMove && !wasCanMove) holdFacingUntil = Time.time + postActionFacingHold;
        wasCanMove = CanMove;

        float tilt = wish.magnitude;
        bool moving = CanMove && tilt >= 0.1f;
        bool runHeld = runAction.IsPressed();
        bool inBattle = stance != null && stance.InBattle;

        // RT drops you out of battle stance: on press, or when held while moving
        if (inBattle && CanMove && (runAction.WasPressedThisFrame() || (runHeld && moving)))
        {
            stance.SetBattle(false);
            inBattle = false;
        }

        // Target speed: steps in stance, run while RT is held, otherwise a stick-scaled walk
        float targetSpeed = 0f;
        if (moving)
        {
            moveDir = wish / tilt;

            if (inBattle)
                targetSpeed = battleStepSpeed * Mathf.Clamp01(tilt);
            else if (runHeld)
                targetSpeed = runSpeed;
            else
                targetSpeed = Mathf.Lerp(walkSpeed * 0.35f, walkSpeed, Mathf.InverseLerp(0.1f, 0.85f, tilt));
        }

        if (!CanMove) currentSpeed = 0f;
        else currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed,
                                              (targetSpeed > currentSpeed ? acceleration : deceleration) * dt);

        // Turning: in battle stance face the nearest enemy, otherwise face where you're walking
        if (CanMove)
        {
            if (inBattle) FaceInBattle(moving);
            else if (moving) TurnToward(moveDir);
        }

        // Gravity and movement
        if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
        verticalVelocity += gravity * dt;

        Vector3 velocity = moveDir * currentSpeed + Vector3.up * verticalVelocity;
        controller.Move(velocity * dt);
    }

    // Battle stance facing:
    //  - an enemy in range: face the nearest one (after a short hold following any action)
    //  - no enemy: keep the current facing, and only turn if the player is actually moving
    void FaceInBattle(bool moving)
    {
        if (Time.time < holdFacingUntil) return;

        Transform focus = GetAutoFocus();
        if (focus != null)
        {
            Vector3 to = focus.position - transform.position;
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f) TurnToward(to);
        }
        else if (moving)
        {
            TurnToward(moveDir);
        }
    }

    void TurnToward(Vector3 dir)
    {
        if (dir.sqrMagnitude < 0.0001f) return;
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
    }

    // Nearest living, standing enemy within range (re-checked a few times per second)
    Transform GetAutoFocus()
    {
        focusTimer -= Time.deltaTime;
        if (focusTimer <= 0f)
        {
            focusTimer = 0.25f;
            autoFocus = null;
            float best = focusRange;

            foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
            {
                if (h.IsDead || h.IsDown) continue;

                Vector3 to = h.transform.position - transform.position;
                to.y = 0f;
                float d = to.magnitude;
                if (d < best) { best = d; autoFocus = h.transform; }
            }
        }
        return autoFocus;
    }
}