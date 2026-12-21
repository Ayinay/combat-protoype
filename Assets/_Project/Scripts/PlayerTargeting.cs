using UnityEngine;
using UnityEngine.InputSystem;

// Lock-on: pick a target, switch targets, tell movement/camera/animator about it.
[RequireComponent(typeof(PlayerMovement), typeof(PlayerHealth), typeof(PlayerAnimator))]
public class PlayerTargeting : MonoBehaviour
{
    [Header("Lock-on")]
    [SerializeField] float lockRange = 12f;       // farthest enemy that can be locked onto
    [SerializeField] float breakRange = 16f;      // lock drops if the target gets farther than this
    [SerializeField] float angleWeight = 0.05f;   // when locking: higher favors enemies in front of you over closer ones

    [Header("Switching")]
    [SerializeField] float stickThreshold = 0.7f; // right stick push needed to switch
    [SerializeField] float switchCooldown = 0.3f;

    [Header("Pivot")]
    [SerializeField] float pivotDuration = 0.45f; // should match the pivot clip's length at its Animator speed
    [SerializeField] float minPivotAngle = 25f;   // smaller turns don't play a pivot animation

    [Header("Marker")]
    [SerializeField] Color markerColor = new Color(1f, 0.25f, 0.2f);

    public bool IsLocked { get; private set; }
    public Health Target { get; private set; }

    InputAction lockAction, switchStick, switchLeft, switchRight;
    PlayerMovement movement;
    PlayerHealth health;
    PlayerAnimator playerAnimator;
    bool stickNeutral = true;
    float nextSwitchTime;

    void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        health = GetComponent<PlayerHealth>();
        playerAnimator = GetComponent<PlayerAnimator>();

        lockAction = new InputAction("LockOn", InputActionType.Button);
        lockAction.AddBinding("<Gamepad>/leftTrigger");
        lockAction.AddBinding("<Keyboard>/q");

        switchStick = new InputAction("SwitchStick", InputActionType.Value);
        switchStick.AddBinding("<Gamepad>/rightStick");

        switchLeft = new InputAction("SwitchLeft", InputActionType.Button);
        switchLeft.AddBinding("<Keyboard>/leftArrow");

        switchRight = new InputAction("SwitchRight", InputActionType.Button);
        switchRight.AddBinding("<Keyboard>/rightArrow");
    }

    void OnEnable()
    {
        lockAction.Enable();
        switchStick.Enable();
        switchLeft.Enable();
        switchRight.Enable();
    }

    void OnDisable()
    {
        lockAction.Disable();
        switchStick.Disable();
        switchLeft.Disable();
        switchRight.Disable();
        Unlock();
    }

    void Update()
    {
        if (health.IsDead)
        {
            if (IsLocked) Unlock();
            return;
        }

        // Lost the target (died, knocked down, destroyed or too far)? Move to the next one or drop the lock
        if (IsLocked && !IsValid(Target, breakRange))
        {
            Health next = FindBestTarget(Target);
            if (next != null) SetTarget(next, false);
            else Unlock();
        }

        if (lockAction.WasPressedThisFrame())
        {
            if (IsLocked)
            {
                Unlock();
            }
            else
            {
                Health best = FindBestTarget(null);
                if (best != null) SetTarget(best, false);
            }
        }

        if (IsLocked) HandleSwitchInput();
    }

    // ---------- Choosing targets ----------

    bool IsValid(Health h, float range)
    {
        if (h == null || h.IsDead || h.IsDown) return false;

        Vector3 to = h.transform.position - transform.position;
        to.y = 0f;
        return to.magnitude <= range;
    }

    // Best enemy to lock onto: close, and in front of you (or in the direction you're pushing)
    Health FindBestTarget(Health exclude)
    {
        Vector3 aim = movement.InputDirection.sqrMagnitude > 0.01f
            ? movement.InputDirection.normalized
            : transform.forward;

        Health best = null;
        float bestScore = float.MaxValue;

        foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h == exclude || !IsValid(h, lockRange)) continue;

            Vector3 to = h.transform.position - transform.position;
            to.y = 0f;
            float score = to.magnitude + Vector3.Angle(aim, to) * angleWeight; // lower is better
            if (score < bestScore) { bestScore = score; best = h; }
        }
        return best;
    }

    // ---------- Switching ----------

    void HandleSwitchInput()
    {
        int dir = 0;
        if (switchLeft.WasPressedThisFrame()) dir = -1;
        else if (switchRight.WasPressedThisFrame()) dir = 1;

        // Right stick: needs a flick (push past the threshold, return to center, push again)
        float x = switchStick.ReadValue<Vector2>().x;
        if (Mathf.Abs(x) < stickThreshold * 0.5f) stickNeutral = true;
        else if (stickNeutral && Mathf.Abs(x) >= stickThreshold)
        {
            dir = x > 0f ? 1 : -1;
            stickNeutral = false;
        }

        if (dir != 0 && Time.time >= nextSwitchTime) SwitchTarget(dir);
    }

    // dir: +1 = to the right on screen, -1 = to the left
    void SwitchTarget(int dir)
    {
        Camera cam = Camera.main;
        float currentX = cam.WorldToViewportPoint(Target.transform.position).x;

        Health best = null;      // closest enemy in the requested direction
        float bestDelta = float.MaxValue;
        Health wrap = null;      // otherwise: the one farthest the other way (wraps around)
        float wrapDelta = 0f;

        foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h == Target || !IsValid(h, lockRange)) continue;

            float delta = (cam.WorldToViewportPoint(h.transform.position).x - currentX) * dir;
            if (delta > 0.001f)
            {
                if (delta < bestDelta) { bestDelta = delta; best = h; }
            }
            else if (wrap == null || delta < wrapDelta)
            {
                wrapDelta = delta;
                wrap = h;
            }
        }

        Health next = best != null ? best : wrap;
        if (next == null) return;

        nextSwitchTime = Time.time + switchCooldown;
        SetTarget(next, true);
    }

    // ---------- Applying the lock ----------

    void SetTarget(Health h, bool withPivot)
    {
        Target = h;
        IsLocked = true;
        movement.FocusTarget = h.transform;
        if (CameraFollow.Instance != null) CameraFollow.Instance.SetLockTarget(h.transform);

        if (withPivot)
        {
            Vector3 to = h.transform.position - transform.position;
            to.y = 0f;
            float turn = Vector3.SignedAngle(transform.forward, to, Vector3.up);

            if (Mathf.Abs(turn) >= minPivotAngle && playerAnimator.PlayPivot(turn > 0f, pivotDuration))
                movement.PivotUntil = Time.time + pivotDuration;
        }
    }

    void Unlock()
    {
        IsLocked = false;
        Target = null;
        if (movement != null)
        {
            movement.FocusTarget = null;
            movement.PivotUntil = 0f;
        }
        if (CameraFollow.Instance != null) CameraFollow.Instance.SetLockTarget(null);
    }

    // ---------- Marker (placeholder: a diamond over the target's head) ----------

    void OnGUI()
    {
        if (!IsLocked || Target == null) return;

        Camera cam = Camera.main;
        Vector3 p = cam.WorldToScreenPoint(Target.transform.position + Vector3.up * 2.4f);
        if (p.z <= 0f) return;

        Vector2 center = new Vector2(p.x, Screen.height - p.y);
        Matrix4x4 oldMatrix = GUI.matrix;
        Color oldColor = GUI.color;

        GUIUtility.RotateAroundPivot(45f, center);
        GUI.color = Color.white;
        GUI.DrawTexture(new Rect(center.x - 10f, center.y - 10f, 20f, 20f), Texture2D.whiteTexture);
        GUI.color = markerColor;
        GUI.DrawTexture(new Rect(center.x - 7f, center.y - 7f, 14f, 14f), Texture2D.whiteTexture);

        GUI.color = oldColor;
        GUI.matrix = oldMatrix;
    }
}