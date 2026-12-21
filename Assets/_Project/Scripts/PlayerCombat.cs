using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

// One move in the combo table. Edit these in the Inspector.
[System.Serializable]
public class ComboMove
{
    public string name = "Move";
    public string sequence = "X";            // buttons that trigger it: X = punch, Y = kick (e.g. "XXY")
    public string animState = "Jab";         // name of the Animator state to play
    public HitType hitType = HitType.Head;   // which reaction the enemy plays
    public bool useHitEvent = false;         // true: damage waits for the "OnHitFrame" event in the clip
    public float windup = 0.10f;             // time from start to the hit landing (used when Use Hit Event is off)
    public float active = 0.08f;             // short pause right after the hit
    public float recovery = 0.25f;           // time before returning to idle if you don't chain
    public float chainTime = 0.06f;          // earliest moment into recovery a buffered press can chain
    public float damage = 10f;
    public float knockback = 1.5f;
    public float hitStopTime = 0.05f;
    public float shakeAmount = 0.10f;
    public float stepForward = 0.4f;         // small step forward if there is no target
    public float range = 1.4f;               // how far away an enemy can be and still be hit
}

// A counter for one kind of enemy attack. The enemy attack names which counter answers it (its Counter ID).
// If several counters share the same ID, one of them is picked at random each time.
[System.Serializable]
public class CounterMove
{
    public string name = "Counter";
    public string id = "HeavyRight";                // matches the enemy attack's Counter ID
    public string animState = "Uppercut";           // the Animator state the player plays
    public HitType hitType = HitType.HeavyHead;     // the reaction the enemy plays (unpaired counters)
    public bool useHitEvent = false;                // true: damage waits for the "OnHitFrame" event in the clip
    public float impactDelay = 0.16f;               // used when Use Hit Event is off: wait this long after arriving
    public float stopDistance = 1.1f;               // how close you end up to the enemy
    public float lungeSpeed = 45f;
    public float damage = 25f;                      // (paired: damage of EACH hit event)
    public float knockback = 3f;
    public float recovery = 0.35f;
    public float hitStopTime = 0.12f;
    public float shakeAmount = 0.30f;

    [Header("Paired counters only (leave Victim State empty for a normal counter)")]
    public string victimState = "";                 // the Animator state the ENEMY plays, in sync with Anim State
    public float pairDuration = 3f;                 // how long the pair lasts: (clip End - Start) / 30, same for both clips
    public float pairStandDistance = 1.0f;          // distance between the two characters when the pair starts
    public float pairSideOffset = 0f;               // sideways shift of the player at the start (right is positive)
    public float pairLyingTime = 2.5f;              // how long the enemy stays down afterwards (the stomp window)
}

[RequireComponent(typeof(PlayerMovement), typeof(PlayerHealth), typeof(PlayerAnimator))]
public class PlayerCombat : MonoBehaviour
{
    enum State { Idle, Attack, Counter, Whiff, Hit, Stomp, Down }

    [Header("Combo (X = punch, Y = kick)")]
    [SerializeField] ComboMove[] moves = DefaultMoves();
    [SerializeField] float comboResetTime = 0.5f;  // pause longer than this and the combo starts over
    [SerializeField] float punchAngle = 55f;       // how far off-center (degrees) a hit still lands
    [SerializeField] float engageFactor = 0.8f;    // lunge and close-in stop at this fraction of a move's range
    [SerializeField] float hitEventTimeout = 1.2f; // how long to wait for a clip's hit event before giving up
    [SerializeField] bool debugHits = false;       // log every hit check (and why it missed)

    [Header("Counter (default: the light enemy's kick)")]
    [SerializeField] float counterRange = 8f;
    [SerializeField] float counterDamage = 15f;
    [SerializeField] float counterKnockback = 14f;   // launches the enemy backward
    [SerializeField] float counterLungeSpeed = 45f;
    [SerializeField] float counterStopDistance = 1.5f;
    [SerializeField] float counterImpactDelay = 0.08f;
    [SerializeField] float counterRecovery = 0.2f;
    [SerializeField] float counterBuffer = 0.2f;     // a counter press up to this long before the window opens still counts
    [SerializeField] float counterWhiffTime = 0.5f;  // lockout after a counter press that found nothing

    [Header("Counters for other attacks (matched by Counter ID; several with the same ID = random pick)")]
    [SerializeField] CounterMove[] specialCounters = DefaultSpecialCounters();

    [Header("Stomp (on a downed enemy)")]
    [SerializeField] float stompRange = 2.5f;          // how close you must be to a downed enemy to get the prompt
    [SerializeField] float stompStandDistance = 1.0f;  // how close to the enemy you stand when stomping
    [SerializeField] float stompDamage = 20f;
    [SerializeField] bool stompUsesHitEvent = true;    // wait for the "OnHitFrame" event in the Stomp clip
    [SerializeField] float stompWindup = 0.35f;        // used when the clip has no hit event
    [SerializeField] float stompRecovery = 0.45f;
    [SerializeField] float stompHitStopTime = 0.10f;
    [SerializeField] float stompShakeAmount = 0.25f;

    [Header("Targeting")]
    [SerializeField] float targetRange = 8f;
    [SerializeField] float targetAngle = 60f;
    [SerializeField] float angleWeight = 0.05f;
    [SerializeField] float lungeSpeed = 30f;

    [Header("Knocked Down")]
    [SerializeField] float knockdownDecay = 20f;     // how quickly the slide stops (higher = shorter slide)
    [SerializeField] float lieMinTime = 0.9f;        // earliest you can kick up (at least the fall animation's length)
    [SerializeField] float lieMaxTime = 1.8f;        // you kick up automatically after this
    [SerializeField] float kickUpDuration = 1.0f;    // length of the kick-up (clip length x 0.9 / state speed)
    [SerializeField] float postKickUpGrace = 0.4f;   // extra invincibility after standing up

    [Header("Getting Hit (without a knockdown)")]
    [SerializeField] float hitStunTime = 0.35f;

    [Header("Juice")]
    [SerializeField] float killHitStopTime = 0.12f;
    [SerializeField] float killShakeAmount = 0.35f;
    [SerializeField] float shakeTime = 0.15f;
    [SerializeField] float counterHitStopTime = 0.15f;
    [SerializeField] float counterShakeAmount = 0.4f;

    InputAction attackAction, kickAction, counterAction, stompAction;
    PlayerMovement movement;
    PlayerHealth playerHealth;
    PlayerAnimator playerAnimator;
    PlayerTargeting targeting;
    CharacterController controller;
    State state = State.Idle;
    Coroutine action;

    string currentSequence = "";   // buttons pressed so far in the current combo
    char bufferedInput;            // one remembered press ('X' or 'Y'), '\0' = none
    float lastAttackEndTime;
    bool hitEventReceived;
    int hitEventCount;             // how many OnHitFrame events have arrived (paired counters can have several)
    float pendingCounterUntil;     // a counter press waiting for its window to open (0 = none)
    CounterMove lastCounterUsed;   // the counter used last time (so the same one isn't picked twice in a row)

    EnemyAI pairTarget;                                  // the enemy in a paired counter right now
    CharacterController pairController;
    readonly List<CharacterController> pairIgnored = new List<CharacterController>();

    EnemyAI stompCandidate;
    float stompTimer;
    GUIStyle promptStyle;

    static ComboMove[] DefaultMoves() => new[]
    {
        // Punches
        new ComboMove { name = "Left Jab",            sequence = "X",     animState = "Jab",          hitType = HitType.Head,      windup = 0.08f, active = 0.06f, recovery = 0.22f, chainTime = 0.05f, damage = 8f,  knockback = 1f,   hitStopTime = 0.04f, shakeAmount = 0.08f, stepForward = 0.4f, range = 1.4f },
        new ComboMove { name = "Right Cross",         sequence = "XX",    animState = "Cross",        hitType = HitType.Head,      windup = 0.10f, active = 0.06f, recovery = 0.24f, chainTime = 0.06f, damage = 10f, knockback = 1.5f, hitStopTime = 0.05f, shakeAmount = 0.10f, stepForward = 0.4f, range = 1.4f },
        new ComboMove { name = "Left Hook",           sequence = "XXX",   animState = "Hook",         hitType = HitType.Body,      windup = 0.12f, active = 0.08f, recovery = 0.26f, chainTime = 0.07f, damage = 12f, knockback = 2f,   hitStopTime = 0.06f, shakeAmount = 0.14f, stepForward = 0.4f, range = 1.4f },
        new ComboMove { name = "Right Uppercut",      sequence = "XXXX",  animState = "Uppercut",     hitType = HitType.HeavyHead, windup = 0.16f, active = 0.10f, recovery = 0.35f, chainTime = 0.10f, damage = 14f, knockback = 3f,   hitStopTime = 0.08f, shakeAmount = 0.20f, stepForward = 0.5f, range = 1.4f },

        // Kick chain (these rely on the "OnHitFrame" event inside each clip)
        new ComboMove { name = "Right Head Kick",     sequence = "Y",     animState = "KickHead",     hitType = HitType.HeavyHead, useHitEvent = true, active = 0.08f, recovery = 0.30f, chainTime = 0.08f, damage = 12f, knockback = 2f,   hitStopTime = 0.07f, shakeAmount = 0.18f, stepForward = 0.5f, range = 1.7f },
        new ComboMove { name = "Left Rib Kick",       sequence = "YY",    animState = "KickRib",      hitType = HitType.HeavyBody, useHitEvent = true, active = 0.08f, recovery = 0.30f, chainTime = 0.08f, damage = 14f, knockback = 2.5f, hitStopTime = 0.07f, shakeAmount = 0.18f, stepForward = 0.4f, range = 1.6f },
        new ComboMove { name = "Spinning Front Kick", sequence = "YYY",   animState = "KickSpin",     hitType = HitType.HeavyHead, useHitEvent = true, active = 0.10f, recovery = 0.55f, chainTime = 0f,    damage = 18f, knockback = 3f,   hitStopTime = 0.10f, shakeAmount = 0.30f, stepForward = 0.5f, range = 1.8f },

        // Punch + kick finishers
        new ComboMove { name = "Leg Sweep",           sequence = "XY",    animState = "LegSweep",     hitType = HitType.KnockDown, useHitEvent = true, active = 0.10f, recovery = 0.50f, chainTime = 0f,    damage = 10f, knockback = 1f,   hitStopTime = 0.08f, shakeAmount = 0.15f, stepForward = 0.4f, range = 1.6f },
        new ComboMove { name = "Left Front Kick",     sequence = "XXY",   animState = "FrontKick",    hitType = HitType.HeavyHead, useHitEvent = true, active = 0.08f, recovery = 0.50f, chainTime = 0f,    damage = 14f, knockback = 3f,   hitStopTime = 0.08f, shakeAmount = 0.20f, stepForward = 0.4f, range = 1.7f },
        new ComboMove { name = "Back Spinning Kick",  sequence = "XXXY",  animState = "BackSpinKick", hitType = HitType.HeavyHead, useHitEvent = true, active = 0.10f, recovery = 0.55f, chainTime = 0f,    damage = 18f, knockback = 3f,   hitStopTime = 0.10f, shakeAmount = 0.30f, stepForward = 0.5f, range = 1.8f },
        new ComboMove { name = "Inward Crescent Kick",sequence = "XXXXY", animState = "CrescentKick", hitType = HitType.Launch,    useHitEvent = true, active = 0.10f, recovery = 0.60f, chainTime = 0f,    damage = 20f, knockback = 10f,  hitStopTime = 0.12f, shakeAmount = 0.35f, stepForward = 0.5f, range = 1.8f },
    };

    // Counters for the heavy enemy's three punches. These reuse your combo animations as placeholders.
    static CounterMove[] DefaultSpecialCounters() => new[]
    {
        new CounterMove { name = "Uppercut Counter", id = "HeavyRight",   animState = "Uppercut",      hitType = HitType.HeavyHead, useHitEvent = false, impactDelay = 0.16f, stopDistance = 1.1f, lungeSpeed = 45f, damage = 25f, knockback = 3f,  recovery = 0.35f, hitStopTime = 0.12f, shakeAmount = 0.30f },
        new CounterMove { name = "Rib Kick Counter", id = "HeavyLeft",    animState = "KickRib",       hitType = HitType.HeavyBody, useHitEvent = true,                       stopDistance = 1.3f, lungeSpeed = 45f, damage = 22f, knockback = 3f,  recovery = 0.35f, hitStopTime = 0.12f, shakeAmount = 0.30f },
        new CounterMove { name = "Crescent Counter", id = "HeavyCharged", animState = "CrescentKick",  hitType = HitType.Launch,    useHitEvent = true,                       stopDistance = 1.5f, lungeSpeed = 45f, damage = 30f, knockback = 10f, recovery = 0.45f, hitStopTime = 0.15f, shakeAmount = 0.40f },
    };

    void Awake()
    {
        movement = GetComponent<PlayerMovement>();
        playerHealth = GetComponent<PlayerHealth>();
        playerAnimator = GetComponent<PlayerAnimator>();
        targeting = GetComponent<PlayerTargeting>();   // optional
        controller = GetComponent<CharacterController>();

        if (moves == null || moves.Length == 0) moves = DefaultMoves();
        if (specialCounters == null || specialCounters.Length == 0) specialCounters = DefaultSpecialCounters();

        attackAction = new InputAction("Attack", InputActionType.Button);
        attackAction.AddBinding("<Mouse>/leftButton");
        attackAction.AddBinding("<Keyboard>/j");
        attackAction.AddBinding("<Gamepad>/buttonWest");

        kickAction = new InputAction("Kick", InputActionType.Button);
        kickAction.AddBinding("<Keyboard>/l");
        kickAction.AddBinding("<Gamepad>/buttonNorth");

        counterAction = new InputAction("Counter", InputActionType.Button);
        counterAction.AddBinding("<Mouse>/rightButton");
        counterAction.AddBinding("<Keyboard>/k");
        counterAction.AddBinding("<Gamepad>/buttonEast");

        stompAction = new InputAction("Stomp", InputActionType.Button);
        stompAction.AddBinding("<Gamepad>/buttonSouth");
        stompAction.AddBinding("<Keyboard>/e");
    }

    void OnEnable()
    {
        attackAction.Enable();
        kickAction.Enable();
        counterAction.Enable();
        stompAction.Enable();
        playerHealth.OnDamaged += OnPlayerDamaged;
        playerHealth.OnKnockedDown += OnPlayerKnockedDown;
    }

    void OnDisable()
    {
        attackAction.Disable();
        kickAction.Disable();
        counterAction.Disable();
        stompAction.Disable();
        playerHealth.OnDamaged -= OnPlayerDamaged;
        playerHealth.OnKnockedDown -= OnPlayerKnockedDown;
        Time.timeScale = 1f; // never leave the game stuck in slow motion
    }

    // Called by PlayerAnimationEvents when a clip reaches its "OnHitFrame" event
    public void OnAnimationHit()
    {
        hitEventReceived = true;
        hitEventCount++;
    }

    void Update()
    {
        if (playerHealth.IsDead)
        {
            if (state != State.Idle) CancelAction();
            currentSequence = "";
            pendingCounterUntil = 0f;
            return;
        }

        // Look for a downed enemy to stomp a few times per second
        stompTimer -= Time.deltaTime;
        if (stompTimer <= 0f)
        {
            stompTimer = 0.1f;
            stompCandidate = FindStompTarget();
        }

        // Counter: pressed now, or pressed a moment ago and still waiting for the window to open
        bool canCounter = state == State.Idle || state == State.Attack;
        if (counterAction.WasPressedThisFrame() && canCounter)
            pendingCounterUntil = Time.time + counterBuffer;

        if (pendingCounterUntil > 0f)
        {
            if (!canCounter)
            {
                pendingCounterUntil = 0f;   // something else took over (a hit, a stomp...)
            }
            else
            {
                EnemyAI target = FindCounterTarget();
                if (target != null)
                {
                    pendingCounterUntil = 0f;
                    Begin(CounterRoutine(target));
                    return;
                }

                if (Time.time >= pendingCounterUntil)
                {
                    pendingCounterUntil = 0f;   // nothing to counter: the press was a mistake
                    Begin(WhiffRoutine());
                    return;
                }
            }
        }

        if (stompAction.WasPressedThisFrame() && CanStompNow())
            Begin(StompRoutine(stompCandidate));
        else if (attackAction.WasPressedThisFrame())
            HandleComboInput('X');
        else if (kickAction.WasPressedThisFrame())
            HandleComboInput('Y');
    }

    // ---------- Action control ----------

    void Begin(IEnumerator routine, bool resetCombo = true)
    {
        CancelAction();
        if (resetCombo) currentSequence = "";
        action = StartCoroutine(routine);
    }

    void CancelAction()
    {
        if (action != null) StopCoroutine(action);
        action = null;
        bufferedInput = '\0';
        hitEventReceived = false;
        playerHealth.SetInvincible(false);
        FinishPair(1.5f);   // if a paired counter was interrupted, release the enemy and restore collisions
        state = State.Idle;
    }

    // ---------- Getting hit ----------

    void OnPlayerDamaged() => Begin(HitRoutine());

    IEnumerator HitRoutine()
    {
        state = State.Hit;
        movement.CanMove = false;
        playerAnimator.PlayHit();

        yield return new WaitForSeconds(hitStunTime);

        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    // ---------- Knocked down ----------

    void OnPlayerKnockedDown(Vector3 knockback) => Begin(KnockedDownRoutine(knockback));

    // Slide back and fall, lie there, then kick up. Can't be hit during any of it.
    IEnumerator KnockedDownRoutine(Vector3 knockback)
    {
        state = State.Down;
        movement.CanMove = false;
        playerHealth.SetInvincible(true);

        // Face the attacker, so falling "backward" matches the clip
        Vector3 slide = knockback;
        slide.y = 0f;
        if (slide.sqrMagnitude > 0.001f)
            transform.rotation = Quaternion.LookRotation(-slide.normalized);

        playerAnimator.PlayMove("KnockedBack", true);

        // Lie there while sliding to a stop. After the minimum time, a button press kicks up early.
        float lying = 0f;
        while (true)
        {
            float dt = Time.deltaTime;
            lying += dt;

            slide = Vector3.MoveTowards(slide, Vector3.zero, knockdownDecay * dt);
            if (slide.sqrMagnitude > 0.0001f) controller.Move(slide * dt);

            bool earlyGetUp = lying >= lieMinTime &&
                (attackAction.WasPressedThisFrame() || kickAction.WasPressedThisFrame() || counterAction.WasPressedThisFrame());

            if (earlyGetUp || lying >= lieMaxTime) break;
            yield return null;
        }

        // Kick up
        playerAnimator.PlayMove("KickUp", true);
        yield return new WaitForSeconds(kickUpDuration);

        playerHealth.SetInvincible(false);
        playerHealth.GrantGrace(postKickUpGrace);
        playerAnimator.EndMove();
        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    // ---------- Combo ----------

    ComboMove FindMove(string sequence)
    {
        foreach (ComboMove m in moves)
            if (m.sequence == sequence) return m;
        return null;
    }

    // True if some longer move starts with this sequence (so the combo can continue)
    bool HasContinuation(string sequence)
    {
        foreach (ComboMove m in moves)
            if (m.sequence.Length > sequence.Length &&
                m.sequence.StartsWith(sequence, System.StringComparison.Ordinal)) return true;
        return false;
    }

    // The move for "what we've pressed so far + this button". If no such move exists, start over with this button.
    ComboMove ResolveMove(string sequence, char input)
    {
        ComboMove m = FindMove(sequence + input);
        if (m == null) m = FindMove(input.ToString());
        return m;
    }

    void HandleComboInput(char input)
    {
        if (state == State.Idle) StartAttack(input);
        else if (state == State.Attack) bufferedInput = input;   // remember one press for the next move
    }

    void StartAttack(char input)
    {
        // Waited too long since the last move? Start over.
        if (Time.time - lastAttackEndTime > comboResetTime) currentSequence = "";

        ComboMove move = ResolveMove(currentSequence, input);
        if (move == null) return;

        Begin(AttackRoutine(move), false);
    }

    IEnumerator AttackRoutine(ComboMove move)
    {
        state = State.Attack;
        movement.CanMove = false;
        bool chained = false;

        while (true)
        {
            bufferedInput = '\0';
            hitEventReceived = false;
            playerAnimator.PlayMove(move.animState, chained);

            float engage = move.range * engageFactor;

            // Pick a direction: input direction if pressing, otherwise where we're facing
            Vector3 dir = movement.InputDirection.sqrMagnitude > 0.01f
                ? movement.InputDirection.normalized
                : transform.forward;
            float lungeDistance = move.stepForward;

            Health target = FindTarget();
            if (target != null)
            {
                Vector3 to = target.transform.position - transform.position;
                to.y = 0f;
                dir = to.normalized;
                lungeDistance = Mathf.Max(0f, to.magnitude - engage);
            }

            transform.rotation = Quaternion.LookRotation(dir);
            yield return Lunge(dir, lungeDistance, lungeSpeed);

            // Wait for the moment of contact, staying glued to the target if it gets pushed away
            float t = 0f;
            if (move.useHitEvent)
            {
                while (!hitEventReceived && t < hitEventTimeout)
                {
                    t += Time.deltaTime;
                    if (target != null) CloseIn(target, engage);
                    yield return null;
                }

                if (!hitEventReceived)
                    Debug.LogWarning($"{move.name}: no 'OnHitFrame' event arrived from the '{move.animState}' clip. " +
                                     "Add the event to the clip, and check Player Animation Events is on the model.");
            }
            else
            {
                while (t < move.windup)
                {
                    t += Time.deltaTime;
                    if (target != null) CloseIn(target, engage);
                    yield return null;
                }
            }

            DoHit(move);                                   // damage lands here
            yield return new WaitForSeconds(move.active);

            // Recovery: a buffered press can chain into the next move
            bool canChain = HasContinuation(move.sequence);
            ComboMove next = null;
            t = 0f;
            while (t < move.recovery)
            {
                t += Time.deltaTime;
                if (canChain && bufferedInput != '\0' && t >= move.chainTime)
                {
                    next = ResolveMove(move.sequence, bufferedInput);
                    if (next != null) break;
                    bufferedInput = '\0';
                }
                yield return null;
            }

            if (next != null)
            {
                move = next;
                chained = true;
                continue;
            }

            // Combo paused (the next press continues it) or finished (the next press starts over)
            currentSequence = canChain ? move.sequence : "";
            break;
        }

        bufferedInput = '\0';
        lastAttackEndTime = Time.time;
        playerAnimator.EndMove();
        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    // Step toward the target until we're at engage distance (keeps hits connected)
    void CloseIn(Health target, float engage)
    {
        if (target == null || target.IsDead || target.IsDown) return;

        Vector3 to = target.transform.position - transform.position;
        to.y = 0f;
        float gap = to.magnitude - engage;
        if (gap > 0.02f)
        {
            Vector3 d = to.normalized;
            controller.Move(d * Mathf.Min(lungeSpeed * Time.deltaTime, gap));
            transform.rotation = Quaternion.LookRotation(d);
        }
    }

    Health FindTarget()
    {
        // Locked on: attack the locked target
        if (targeting != null && targeting.IsLocked && targeting.Target != null)
        {
            Health locked = targeting.Target;
            if (!locked.IsDead && !locked.IsDown)
            {
                Vector3 d = locked.transform.position - transform.position;
                d.y = 0f;
                if (d.magnitude <= targetRange) return locked;
            }
        }

        // Otherwise: freeflow, the enemy closest to where you're pushing
        Vector3 aim = movement.InputDirection.sqrMagnitude > 0.01f
            ? movement.InputDirection.normalized
            : transform.forward;

        Health best = null;
        float bestScore = float.MaxValue;

        foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h.IsDead || h.IsDown) continue;   // don't chase enemies lying on the ground

            Vector3 to = h.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist > targetRange || dist < 0.01f) continue;

            float angle = Vector3.Angle(aim, to);
            if (angle > targetAngle) continue;

            float score = dist + angle * angleWeight; // lower is better
            if (score < bestScore) { bestScore = score; best = h; }
        }
        return best;
    }

    void DoHit(ComboMove move)
    {
        bool anyHit = false;
        bool anyKill = false;
        float nearestDist = float.MaxValue;
        float nearestAngle = 0f;

        foreach (Health h in FindObjectsByType<Health>(FindObjectsSortMode.None))
        {
            if (h.IsDead || h.IsDown) continue;

            Vector3 to = h.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            float angle = dist > 0.01f ? Vector3.Angle(transform.forward, to) : 0f;

            if (dist < nearestDist) { nearestDist = dist; nearestAngle = angle; }

            if (dist > move.range) continue;
            if (angle > punchAngle) continue;

            Vector3 dir = dist > 0.01f ? to / dist : transform.forward;
            anyHit = true;
            if (h.TakeDamage(move.damage, dir * move.knockback, move.hitType)) anyKill = true;
        }

        if (debugHits)
        {
            if (anyHit) Debug.Log($"{move.name}: HIT");
            else Debug.Log($"{move.name}: MISS. Nearest enemy {nearestDist:0.0} m away, {nearestAngle:0} deg off-center " +
                           $"(this move reaches {move.range:0.0} m within {punchAngle:0} deg).");
        }

        if (anyHit)
            HitFeedback(anyKill ? killHitStopTime : move.hitStopTime,
                        anyKill ? killShakeAmount : move.shakeAmount);
    }

    // ---------- Stomp ----------

    // The closest downed enemy that is currently stompable and within range
    EnemyAI FindStompTarget()
    {
        EnemyAI best = null;
        float bestDist = stompRange;

        foreach (EnemyAI e in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            if (!e.CanBeStomped) continue;

            Vector3 to = e.transform.position - transform.position;
            to.y = 0f;
            float d = to.magnitude;
            if (d < bestDist) { bestDist = d; best = e; }
        }
        return best;
    }

    bool CanStompNow() =>
        stompCandidate != null && stompCandidate.CanBeStomped &&
        (state == State.Idle || state == State.Attack || state == State.Whiff);

    IEnumerator StompRoutine(EnemyAI target)
    {
        state = State.Stomp;
        movement.CanMove = false;
        hitEventReceived = false;
        playerAnimator.PlayMove("Stomp", false);

        // Step up next to the enemy and face it
        Vector3 to = target.transform.position - transform.position;
        to.y = 0f;
        Vector3 dir = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
        transform.rotation = Quaternion.LookRotation(dir);
        yield return Lunge(dir, Mathf.Max(0f, to.magnitude - stompStandDistance), lungeSpeed);

        // Wait for the foot to land
        float t = 0f;
        if (stompUsesHitEvent)
        {
            while (!hitEventReceived && t < hitEventTimeout)
            {
                t += Time.deltaTime;
                yield return null;
            }

            if (!hitEventReceived)
                Debug.LogWarning("Stomp: no 'OnHitFrame' event arrived from the 'Stomp' clip. " +
                                 "Add the event to the clip, or untick Stomp Uses Hit Event.");
        }
        else
        {
            while (t < stompWindup)
            {
                t += Time.deltaTime;
                yield return null;
            }
        }

        // Stomp (the enemy may have died or got up in the meantime)
        if (target != null)
        {
            Health h = target.GetComponent<Health>();
            if (h != null && !h.IsDead)
            {
                bool kill = h.TakeDamage(stompDamage, Vector3.zero, HitType.Body);
                target.OnStomped();
                HitFeedback(kill ? killHitStopTime : stompHitStopTime,
                            kill ? killShakeAmount : stompShakeAmount);
            }
        }

        yield return new WaitForSeconds(stompRecovery);

        playerAnimator.EndMove();
        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    // Button prompt over the downed enemy (placeholder UI)
    void OnGUI()
    {
        if (playerHealth == null || playerHealth.IsDead || !CanStompNow()) return;

        Camera cam = Camera.main;
        Vector3 p = cam.WorldToScreenPoint(stompCandidate.transform.position + Vector3.up * 1.2f);
        if (p.z <= 0f) return;

        if (promptStyle == null)
        {
            promptStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 22,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter
            };
        }

        string text = "[A / E]  Stomp";
        Rect r = new Rect(p.x - 120f, Screen.height - p.y - 20f, 240f, 40f);

        promptStyle.normal.textColor = Color.black;
        GUI.Label(new Rect(r.x + 2f, r.y + 2f, r.width, r.height), text, promptStyle);
        promptStyle.normal.textColor = Color.white;
        GUI.Label(r, text, promptStyle);
    }

    // ---------- Counter ----------

    EnemyAI FindCounterTarget()
    {
        EnemyAI best = null;
        float bestDist = float.MaxValue;

        foreach (EnemyAI e in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
        {
            if (!e.CanBeCountered) continue;

            Vector3 to = e.transform.position - transform.position;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist > counterRange) continue;

            if (dist < bestDist) { bestDist = dist; best = e; }
        }
        return best;
    }

    // The counter that answers this attack, or null to use the default (the light kick's counter).
    // If several counters share the same ID, one is picked at random (never the same one twice in a row).
    CounterMove FindSpecialCounter(string id)
    {
        if (string.IsNullOrEmpty(id)) return null;

        int matches = 0;
        foreach (CounterMove c in specialCounters)
            if (c.id == id) matches++;
        if (matches == 0) return null;

        CounterMove pick = null;
        for (int tries = 0; tries < 10; tries++)
        {
            int n = Random.Range(0, matches);
            foreach (CounterMove c in specialCounters)
            {
                if (c.id != id) continue;
                if (n-- == 0) { pick = c; break; }
            }
            if (matches == 1 || pick != lastCounterUsed) break;
        }

        lastCounterUsed = pick;
        return pick;
    }

    IEnumerator CounterRoutine(EnemyAI target)
    {
        CounterMove special = FindSpecialCounter(target.CurrentCounterId);

        // A paired counter (a takedown or throw): both characters play matching animations
        if (special != null && !string.IsNullOrEmpty(special.victimState))
        {
            yield return PairedCounter(target, special);
            yield break;
        }

        state = State.Counter;
        movement.CanMove = false;
        playerHealth.SetInvincible(true);
        hitEventReceived = false;

        if (special == null) playerAnimator.PlayCounter();
        else playerAnimator.PlayMove(special.animState, false);

        // Rush to the enemy
        float stopDistance = special != null ? special.stopDistance : counterStopDistance;
        float speed = special != null ? special.lungeSpeed : counterLungeSpeed;

        Vector3 to = target.transform.position - transform.position;
        to.y = 0f;
        Vector3 dir = to.sqrMagnitude > 0.001f ? to.normalized : transform.forward;
        transform.rotation = Quaternion.LookRotation(dir);
        yield return Lunge(dir, Mathf.Max(0f, to.magnitude - stopDistance), speed);

        // Wait for the moment of impact
        if (special != null && special.useHitEvent)
        {
            float t = 0f;
            while (!hitEventReceived && t < hitEventTimeout)
            {
                t += Time.deltaTime;
                yield return null;
            }

            if (!hitEventReceived)
                Debug.LogWarning($"{special.name}: no 'OnHitFrame' event arrived from the '{special.animState}' clip.");
        }
        else
        {
            yield return new WaitForSeconds(special != null ? special.impactDelay : counterImpactDelay);
        }

        // Strike (the enemy may have died or vanished in the meantime)
        if (target != null)
        {
            Vector3 hitDir = target.transform.position - transform.position;
            hitDir.y = 0f;
            hitDir = hitDir.sqrMagnitude > 0.001f ? hitDir.normalized : transform.forward;
            transform.rotation = Quaternion.LookRotation(hitDir);

            float dmg = special != null ? special.damage : counterDamage;
            float kb = special != null ? special.knockback : counterKnockback;
            HitType type = special != null ? special.hitType : HitType.Launch;
            float stop = special != null ? special.hitStopTime : counterHitStopTime;
            float shake = special != null ? special.shakeAmount : counterShakeAmount;

            bool kill = target.GetComponent<Health>().TakeDamage(dmg, hitDir * kb, type);
            HitFeedback(kill ? stop * 1.5f : stop, kill ? shake * 1.5f : shake);
        }

        yield return new WaitForSeconds(special != null ? special.recovery : counterRecovery);

        playerHealth.SetInvincible(false);
        if (special != null) playerAnimator.EndMove();
        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    // ---------- Paired counter (takedown / throw) ----------

    // Both characters line up exactly, play their matching clips, and the enemy is left lying down for a stomp
    IEnumerator PairedCounter(EnemyAI target, CounterMove c)
    {
        state = State.Counter;
        movement.CanMove = false;
        playerHealth.SetInvincible(true);

        // The bodies overlap during the pair, and other enemies must not push either of them,
        // so the player and the grabbed enemy ignore every enemy's collider until it's over
        pairTarget = target;
        pairController = target.GetComponent<CharacterController>();
        SetPairCollisions(true);

        target.BeginGrab();

        // Line up: stand at the start distance in front of the enemy, facing each other
        Vector3 toEnemy = target.transform.position - transform.position;
        toEnemy.y = 0f;
        Vector3 dir = toEnemy.sqrMagnitude > 0.001f ? toEnemy.normalized : transform.forward;
        Vector3 right = Vector3.Cross(Vector3.up, dir);

        Vector3 stand = target.transform.position - dir * c.pairStandDistance + right * c.pairSideOffset;
        Vector3 move = stand - transform.position;
        move.y = 0f;

        transform.rotation = Quaternion.LookRotation(dir);
        target.transform.rotation = Quaternion.LookRotation(-dir);
        if (move.sqrMagnitude > 0.0001f)
            yield return Lunge(move.normalized, move.magnitude, c.lungeSpeed);

        // Snap to the exact starting spot, so every run begins at the same distance
        SnapTo(stand);

        // Both clips start together
        hitEventReceived = false;
        hitEventCount = 0;
        int handled = 0;
        playerAnimator.PlayMove(c.animState, false);
        target.PlayPairedVictim(c.victimState);

        // Play the pair; every hit event deals damage
        float t = 0f;
        while (t < c.pairDuration)
        {
            t += Time.deltaTime;

            while (hitEventCount > handled)
            {
                handled++;
                PairHit(target, c);
            }
            yield return null;
        }

        // No events in the clip? Still deal the damage once, at the end
        if (handled == 0) PairHit(target, c);

        // If the two ended up overlapping, step apart before collisions come back
        if (target != null)
        {
            Vector3 apart = transform.position - target.transform.position;
            apart.y = 0f;
            float d = apart.magnitude;
            if (d < 1.1f) controller.Move((d > 0.01f ? apart / d : -dir) * (1.1f - d));
        }

        FinishPair(c.pairLyingTime);

        playerHealth.SetInvincible(false);
        playerAnimator.EndMove();
        movement.CanMove = true;
        state = State.Idle;
        action = null;
    }

    void SnapTo(Vector3 position)
    {
        position.y = transform.position.y;
        controller.enabled = false;   // a CharacterController has to be off to be teleported
        transform.position = position;
        controller.enabled = true;
    }

    void PairHit(EnemyAI target, CounterMove c)
    {
        if (target == null) return;

        Health h = target.GetComponent<Health>();
        if (h == null || h.IsDead) return;

        bool kill = h.TakeDamage(c.damage, Vector3.zero, HitType.Body);
        HitFeedback(kill ? c.hitStopTime * 1.5f : c.hitStopTime, kill ? c.shakeAmount * 1.5f : c.shakeAmount);
    }

    // Switches collisions off (or back on) between the player / grabbed enemy and every enemy
    void SetPairCollisions(bool ignore)
    {
        if (ignore)
        {
            pairIgnored.Clear();
            foreach (EnemyAI e in FindObjectsByType<EnemyAI>(FindObjectsSortMode.None))
            {
                CharacterController cc = e.GetComponent<CharacterController>();
                if (cc == null || !cc.enabled) continue;

                Physics.IgnoreCollision(controller, cc, true);
                if (pairController != null && cc != pairController)
                    Physics.IgnoreCollision(pairController, cc, true);

                pairIgnored.Add(cc);
            }
        }
        else
        {
            foreach (CharacterController cc in pairIgnored)
            {
                if (cc == null) continue;

                Physics.IgnoreCollision(controller, cc, false);
                if (pairController != null && cc != pairController)
                    Physics.IgnoreCollision(pairController, cc, false);
            }
            pairIgnored.Clear();
        }
    }

    // Ends a paired counter (or cleans up after an interrupted one): collisions back on, enemy lies down
    void FinishPair(float lyingTime)
    {
        if (pairTarget == null && pairController == null && pairIgnored.Count == 0) return;

        SetPairCollisions(false);
        if (pairTarget != null) pairTarget.EndGrab(lyingTime);

        pairController = null;
        pairTarget = null;
    }

    // Counter pressed with nothing to counter: short lockout (you can still move)
    IEnumerator WhiffRoutine()
    {
        state = State.Whiff;
        movement.CanMove = true;
        Debug.Log("Counter whiffed");

        yield return new WaitForSeconds(counterWhiffTime);

        state = State.Idle;
        action = null;
    }

    // ---------- Helpers ----------

    IEnumerator Lunge(Vector3 dir, float distance, float speed)
    {
        float moved = 0f;
        while (moved < distance)
        {
            float step = Mathf.Min(speed * Time.deltaTime, distance - moved);
            controller.Move(dir * step);
            moved += step;
            yield return null;
        }
    }

    void HitFeedback(float stopTime, float shake)
    {
        StartCoroutine(HitStop(stopTime));
        if (CameraFollow.Instance != null)
            CameraFollow.Instance.Shake(shake, shakeTime);
    }

    IEnumerator HitStop(float duration)
    {
        Time.timeScale = 0.05f;
        yield return new WaitForSecondsRealtime(duration);
        Time.timeScale = 1f;
    }

    void OnDrawGizmosSelected()
    {
        // Yellow: the longest reach of any move. Cyan: targeting range. Green: stomp prompt range.
        float reach = 1.4f;
        if (moves != null)
            foreach (ComboMove m in moves) reach = Mathf.Max(reach, m.range);

        Vector3 c = transform.position + Vector3.up;
        Gizmos.color = Color.yellow;
        Gizmos.DrawWireSphere(c, reach);
        Gizmos.DrawLine(c, c + Quaternion.Euler(0f, -punchAngle, 0f) * transform.forward * reach);
        Gizmos.DrawLine(c, c + Quaternion.Euler(0f, punchAngle, 0f) * transform.forward * reach);
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position, targetRange);
        Gizmos.color = Color.green;
        Gizmos.DrawWireSphere(transform.position, stompRange);
    }
}