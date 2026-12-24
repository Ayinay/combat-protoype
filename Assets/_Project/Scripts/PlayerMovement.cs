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

    [Header("Crouching (LS press / C toggles)")]
    [SerializeField] float crouchSpeed = 1.4f;           // full stick tilt while crouched (the Crouched Walking clip strides at about 1.4 m/s)
    [SerializeField] float crouchHeight = 1.2f;          // capsule height while crouched (the feet stay on the ground)
    [SerializeField] float crouchTransitionMax = 1.5f;   // safety: never stay locked in a stand/crouch animation longer than this

    [Header("Standing jump (clip: Jump)")]
    [SerializeField] float jumpUpHeight = 0.6f;            // peak height in meters
    [SerializeField] float jumpUpTakeoffDelay = 0.75f;     // seconds from the press until the feet leave the ground (the clip's crouch-down)
    [SerializeField] float jumpUpFlightTime = 0.55f;       // seconds in the air. If you speed the state up, divide both times by the speed

    [Header("Running jump (clip: Running Jump)")]
    [SerializeField] float jumpForwardHeight = 0.6f;
    [SerializeField] float jumpForwardTakeoffDelay = 0f;   // this clip leaves the ground straight away
    [SerializeField] float jumpForwardFlightTime = 0.65f;
    [SerializeField] float forwardJumpMinSpeed = 3f;       // moving at least this fast = running jump

    [Header("Jumping (both)")]
    [SerializeField] float airAcceleration = 10f;          // how quickly you can steer in the air

    [Header("Animator state names")]
    [SerializeField] string jumpUpState = "JumpUp";
    [SerializeField] string jumpForwardState = "JumpForward";
    [SerializeField] string standToCrouchState = "StandToCrouch";
    [SerializeField] string crouchState = "Crouch";              // crouch idle + crouch walk, blended by "Speed"
    [SerializeField] string crouchToStandState = "CrouchToStand";

    [Header("General")]
    [SerializeField] float turnSpeed = 720f;
    [SerializeField] float gravity = -20f;

    enum CrouchPhase { Standing, Entering, Crouched, Exiting }

    public bool CanMove { get; set; } = true;
    public bool IsAirborne { get; private set; }          // jumped and not landed yet
    public bool IsCrouching => crouch == CrouchPhase.Entering || crouch == CrouchPhase.Crouched;
    public Vector3 InputDirection { get; private set; }   // camera-relative, ignores CanMove

    CharacterController controller;
    PlayerStance stance;
    PlayerAnimator playerAnimator;
    PlayerCombat combat;
    PlayerHealth health;
    InputAction moveAction, runAction, jumpKeyAction, jumpPadAction, crouchAction;
    Transform cam;
    float verticalVelocity;
    float currentSpeed;
    Vector3 moveDir = Vector3.forward;
    Transform autoFocus;
    float focusTimer;
    bool wasCanMove = true;
    float holdFacingUntil;

    // Crouch
    CrouchPhase crouch = CrouchPhase.Standing;
    float crouchPhaseStart;
    float standHeight;
    Vector3 standCenter;

    // Jump
    Vector3 airVelocity;
    float airMaxSpeed;
    float jumpGravity;
    float jumpLaunchSpeed;   // upward speed at the moment the feet leave the ground
    float takeoffAt;         // Time.time at which they do
    bool jumpWindup;         // pressed, but still crouching down before leaving the ground
    float airTimer;
    string currentJumpState;
    string landedJumpState;   // set on landing: once that animation has finished, hand back to Locomotion

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        stance = GetComponent<PlayerStance>();
        playerAnimator = GetComponent<PlayerAnimator>();
        combat = GetComponent<PlayerCombat>();
        health = GetComponent<PlayerHealth>();
        cam = Camera.main.transform;

        standHeight = controller.height;
        standCenter = controller.center;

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

        // A is also the stomp button: it only jumps when there is nothing to stomp (see Update). Space always jumps.
        jumpPadAction = new InputAction("JumpPad", InputActionType.Button);
        jumpPadAction.AddBinding("<Gamepad>/buttonSouth");
        jumpKeyAction = new InputAction("JumpKey", InputActionType.Button);
        jumpKeyAction.AddBinding("<Keyboard>/space");

        crouchAction = new InputAction("Crouch", InputActionType.Button);
        crouchAction.AddBinding("<Gamepad>/leftStickPress");
        crouchAction.AddBinding("<Keyboard>/c");
    }

    void OnEnable()
    {
        moveAction.Enable();
        runAction.Enable();
        jumpPadAction.Enable();
        jumpKeyAction.Enable();
        crouchAction.Enable();

        if (health != null)
        {
            health.OnDamaged += OnHurt;
            health.OnKnockedDown += OnKnockedDown;
            health.OnDied += OnDied;
            health.OnRespawned += OnRespawned;
        }
    }

    void OnDisable()
    {
        moveAction.Disable();
        runAction.Disable();
        jumpPadAction.Disable();
        jumpKeyAction.Disable();
        crouchAction.Disable();

        if (health != null)
        {
            health.OnDamaged -= OnHurt;
            health.OnKnockedDown -= OnKnockedDown;
            health.OnDied -= OnDied;
            health.OnRespawned -= OnRespawned;
        }
    }

    // Getting hurt or dying: stand up at once (the hit / death animation takes over)
    void OnHurt() { CancelJumpWindup(); if (crouch != CrouchPhase.Standing) StandUp(false); }
    void OnKnockedDown(Vector3 knockback) { CancelJumpWindup(); if (crouch != CrouchPhase.Standing) StandUp(false); }
    void OnDied() { CancelJumpWindup(); if (crouch != CrouchPhase.Standing) StandUp(false); }

    void OnRespawned()
    {
        jumpWindup = false;
        IsAirborne = false;
        verticalVelocity = 0f;
        airVelocity = Vector3.zero;
        landedJumpState = null;
        if (crouch != CrouchPhase.Standing) StandUp(false);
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
        bool alive = health == null || !health.IsDead;
        bool runHeld = runAction.IsPressed();
        bool runPressed = runAction.WasPressedThisFrame();

        UpdateCrouchPhase();
        UpdateLandingHandoff(tilt);

        bool inBattle = stance != null && stance.InBattle;

        // Crouched or crouching, and something takes over: stand up straight away.
        //  - a combat button (battle stance): the attack animation is already playing, so leave the Animator alone
        //  - running: blend back to normal movement
        if (!IsAirborne && IsCrouching)
        {
            if (inBattle) StandUp(false);
            else if (CanMove && (runPressed || (runHeld && tilt >= 0.1f))) StandUp(true);
        }

        bool crouchLocked = crouch == CrouchPhase.Entering || crouch == CrouchPhase.Exiting;
        bool moving = CanMove && !crouchLocked && tilt >= 0.1f;
        bool grounded = controller.isGrounded;

        // RT drops you out of battle stance: on press, or when held while moving
        if (inBattle && CanMove && !IsAirborne && (runPressed || (runHeld && moving)))
        {
            stance.SetBattle(false);
            inBattle = false;
        }

        // Crouch toggle (LS / C): only on the ground, when nothing else has control
        if (crouchAction.WasPressedThisFrame() && CanMove && alive && !IsAirborne && grounded)
        {
            if (crouch == CrouchPhase.Standing) EnterCrouch();
            else if (crouch == CrouchPhase.Crouched) ExitCrouch();
        }

        // Jump (A / Space). A stomps instead if there is a downed enemy to stomp.
        bool jumpPressed = jumpKeyAction.WasPressedThisFrame() ||
                           (jumpPadAction.WasPressedThisFrame() && !(combat != null && combat.CanStomp));
        if (jumpPressed && CanMove && alive && !IsAirborne && grounded &&
            crouch != CrouchPhase.Entering && crouch != CrouchPhase.Exiting)
        {
            StartJump(inBattle);
            inBattle = false;
        }

        crouchLocked = crouch == CrouchPhase.Entering || crouch == CrouchPhase.Exiting;
        moving = CanMove && !crouchLocked && tilt >= 0.1f && !IsAirborne;

        Vector3 horizontal;

        if (IsAirborne && jumpWindup)
        {
            // Crouching down for the jump: stay on the ground until the feet leave it
            if (Time.time >= takeoffAt)
            {
                jumpWindup = false;
                verticalVelocity = jumpLaunchSpeed;
            }
            else
            {
                verticalVelocity = -2f;
            }

            currentSpeed = 0f;
            horizontal = Vector3.zero;
        }
        else if (IsAirborne)
        {
            // In the air: keep the takeoff momentum, steer a little
            airTimer += dt;
            if (CanMove)
                airVelocity = Vector3.MoveTowards(airVelocity, wish * airMaxSpeed, airAcceleration * dt);

            currentSpeed = airVelocity.magnitude;
            if (airVelocity.sqrMagnitude > 0.25f)
            {
                moveDir = airVelocity.normalized;
                if (CanMove) TurnToward(moveDir);
            }

            verticalVelocity += jumpGravity * dt;
            horizontal = airVelocity;
        }
        else
        {
            // Target speed: crouch walk, steps in stance, run while RT is held, otherwise a stick-scaled walk
            float targetSpeed = 0f;
            if (moving)
            {
                moveDir = wish / tilt;
                float walkScale = Mathf.InverseLerp(0.1f, 0.85f, tilt);

                if (crouch == CrouchPhase.Crouched)
                    targetSpeed = Mathf.Lerp(crouchSpeed * 0.35f, crouchSpeed, walkScale);
                else if (inBattle)
                    targetSpeed = battleStepSpeed * Mathf.Clamp01(tilt);
                else if (runHeld)
                    targetSpeed = runSpeed;
                else
                    targetSpeed = Mathf.Lerp(walkSpeed * 0.35f, walkSpeed, walkScale);
            }

            if (!CanMove || crouchLocked) currentSpeed = 0f;
            else currentSpeed = Mathf.MoveTowards(currentSpeed, targetSpeed,
                                                  (targetSpeed > currentSpeed ? acceleration : deceleration) * dt);

            // Turning: in battle stance face the nearest enemy, otherwise face where you're walking
            if (CanMove && !crouchLocked)
            {
                if (inBattle) FaceInBattle(moving);
                else if (moving) TurnToward(moveDir);
            }

            if (controller.isGrounded && verticalVelocity < 0f) verticalVelocity = -2f;
            verticalVelocity += gravity * dt;
            horizontal = moveDir * currentSpeed;
        }

        controller.Move((horizontal + Vector3.up * verticalVelocity) * dt);

        // Touched down?
        if (IsAirborne && !jumpWindup && airTimer > 0.1f && controller.isGrounded && verticalVelocity <= 0f)
            Land();
    }

    // ---------- Crouching ----------

    void EnterCrouch()
    {
        if (stance != null && stance.InBattle) stance.SetBattle(false);

        crouch = CrouchPhase.Entering;
        crouchPhaseStart = Time.time;
        currentSpeed = 0f;
        SetCapsule(true);
        if (playerAnimator != null) playerAnimator.PlayState(standToCrouchState, 0.1f);
    }

    void ExitCrouch()
    {
        crouch = CrouchPhase.Exiting;
        crouchPhaseStart = Time.time;
        currentSpeed = 0f;
        SetCapsule(false);
        if (playerAnimator != null) playerAnimator.PlayState(crouchToStandState, 0.1f);
    }

    // Straight back to standing, skipping the stand-up animation.
    // touchAnimator = false when something else (an attack, a hit, death) is already driving the Animator.
    void StandUp(bool touchAnimator)
    {
        crouch = CrouchPhase.Standing;
        SetCapsule(false);
        if (touchAnimator && playerAnimator != null) playerAnimator.EndMove();
    }

    // Once the stand-to-crouch / crouch-to-stand animation has played, move on to the next pose
    void UpdateCrouchPhase()
    {
        if (crouch != CrouchPhase.Entering && crouch != CrouchPhase.Exiting) return;

        string clip = crouch == CrouchPhase.Entering ? standToCrouchState : crouchToStandState;
        float elapsed = Time.time - crouchPhaseStart;
        bool done = elapsed >= crouchTransitionMax ||
                    playerAnimator == null ||
                    (elapsed > 0.15f && !playerAnimator.IsPlaying(clip, 0.9f));
        if (!done) return;

        if (crouch == CrouchPhase.Entering)
        {
            crouch = CrouchPhase.Crouched;
            if (CanMove && playerAnimator != null) playerAnimator.PlayState(crouchState, 0.15f);
        }
        else
        {
            crouch = CrouchPhase.Standing;
            if (CanMove && playerAnimator != null && playerAnimator.IsInState(clip)) playerAnimator.EndMove();
        }
    }

    // Shrink the capsule while crouched, keeping the feet where they are
    void SetCapsule(bool crouched)
    {
        float h = crouched ? crouchHeight : standHeight;
        controller.height = h;
        controller.center = standCenter + Vector3.down * ((standHeight - h) * 0.5f);
    }

    // ---------- Jumping ----------

    void StartJump(bool wasInBattle)
    {
        if (wasInBattle && stance != null) stance.SetBattle(false);
        if (crouch != CrouchPhase.Standing) StandUp(false);   // the jump animation takes over from the crouch

        bool forward = currentSpeed >= forwardJumpMinSpeed;
        float height = forward ? jumpForwardHeight : jumpUpHeight;
        float flight = Mathf.Max(0.1f, forward ? jumpForwardFlightTime : jumpUpFlightTime);
        float delay = Mathf.Max(0f, forward ? jumpForwardTakeoffDelay : jumpUpTakeoffDelay);

        // A symmetric arc that peaks at the jump height and lands after the flight time
        jumpGravity = -8f * height / (flight * flight);
        jumpLaunchSpeed = 4f * height / flight;

        // With a wind-up you stand still while crouching down; without one the run carries you into the air
        airVelocity = delay <= 0f && currentSpeed > 0.1f ? moveDir * currentSpeed : Vector3.zero;
        airMaxSpeed = Mathf.Max(currentSpeed, walkSpeed);
        airTimer = 0f;
        IsAirborne = true;   // committed: no attacking from here on

        jumpWindup = delay > 0f;
        takeoffAt = Time.time + delay;
        if (!jumpWindup) verticalVelocity = jumpLaunchSpeed;

        currentJumpState = forward ? jumpForwardState : jumpUpState;
        landedJumpState = null;
        if (playerAnimator != null) playerAnimator.PlayState(currentJumpState, 0.1f);
    }

    // Hit (or died) while still crouching down for a jump: the jump never happens
    void CancelJumpWindup()
    {
        if (!jumpWindup) return;

        jumpWindup = false;
        IsAirborne = false;
        verticalVelocity = -2f;
        airVelocity = Vector3.zero;
    }

    void Land()
    {
        IsAirborne = false;
        verticalVelocity = -2f;
        currentSpeed = Mathf.Min(airVelocity.magnitude, runSpeed);

        // Let the landing part of the animation finish, then go back to Locomotion (see UpdateLandingHandoff)
        landedJumpState = currentJumpState;
    }

    // After landing: once the jump animation has finished (or the player starts moving), blend back to Locomotion.
    // If an attack, hit, etc. has taken over the Animator in the meantime, leave it alone.
    void UpdateLandingHandoff(float tilt)
    {
        if (landedJumpState == null || playerAnimator == null) return;

        if (!playerAnimator.IsInState(landedJumpState))
        {
            landedJumpState = null;
        }
        else if (CanMove && (tilt >= 0.1f || !playerAnimator.IsPlaying(landedJumpState, 0.95f)))
        {
            playerAnimator.EndMove();
            landedJumpState = null;
        }
    }

    // ---------- Facing ----------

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
