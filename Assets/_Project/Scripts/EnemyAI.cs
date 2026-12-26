using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum AttackKind { LightKick, HeavyPunches }   // an old "HeavyCombo" setting (value 1) becomes HeavyPunches

// One punch type of the heavy enemy. One of them is picked at random per attack. Edit these in the Inspector.
[System.Serializable]
public class HeavyPunch
{
    public string name = "Punch";
    public string animState = "HeavyRight";    // name of the Animator state to play
    public string counterId = "";              // which counter answers this punch (empty = same as Anim State)
    public float hitTime = 0.6f;               // seconds from the start of the punch to the moment it lands
    public float counterWindow = 0f;           // seconds before the hit that the counter window (the yellow flash) opens. 0 = use the enemy's own Counter Window
    public float recover = 0.5f;               // seconds after it lands before the enemy is active again
    public float damage = 12f;
    public float reach = 1.7f;                 // how far away the player can be and still get hit
    public bool knockDown = false;             // true: a connected punch knocks the player back and down
    public float knockback = 10f;              // used when Knock Down is on
}

[RequireComponent(typeof(CharacterController), typeof(Health), typeof(EnemyAnimator))]
public class EnemyAI : MonoBehaviour
{
    enum State { Approach, Circle, Attack, Stunned, Dizzy, Down }

    [Header("Attack Type")]
    [SerializeField] AttackKind attackKind = AttackKind.LightKick;
    [SerializeField] bool armorDuringAttack = false;   // light hits (jab, cross, hook) don't interrupt its attack

    [Header("Movement")]
    [SerializeField] float moveSpeed = 3.5f;
    [SerializeField] float circleSpeed = 2.5f;
    [SerializeField] float turnSpeed = 540f;
    [SerializeField] float ringDistance = 4f;      // distance it likes to keep while circling

    [Header("Spacing (keeps enemies from piling into one spot)")]
    [SerializeField] float separationRadius = 3f;    // enemies closer than this push each other apart
    [SerializeField] float separationStrength = 8f;  // push speed (m/s) when two enemies overlap; fades to 0 at the radius
    [SerializeField] float separationSwirl = 0.6f;   // sideways slide around the other enemy, so a queue breaks up instead of jamming

    [Header("Attack (both kinds)")]
    [SerializeField] float attackDelayMin = 1.5f;  // random wait between attack attempts
    [SerializeField] float attackDelayMax = 3.5f;
    [SerializeField] float maxAttackStartDistance = 5f;
    [SerializeField] Color telegraphColor = new Color(1f, 0.6f, 0f);
    [SerializeField] float counterWindow = 0.45f;  // how long before the hit the counter works (the yellow flash)
    [SerializeField] Color counterColor = new Color(1f, 0.95f, 0.2f);
    [SerializeField] float recoveryTime = 0.8f;    // vulnerable time after the attack

    [Header("Light Kick (Attack Kind = LightKick)")]
    [SerializeField] string lightCounterId = "LightKick";   // the counter that answers the kick
    [SerializeField] float telegraphTime = 0.5f;   // warning time; the foot should connect around here
    [SerializeField] float strikeTime = 0.2f;      // how long the kick can hit, starting at telegraphTime
    [SerializeField] float hitRadius = 1f;
    [SerializeField] float hitReach = 1f;
    [SerializeField] float damage = 10f;
    [SerializeField] float playerKnockback = 10f;  // how hard a landed kick throws the player back (about 2.5 m at 10)

    [Header("Leap (match these to the kick clip)")]
    [SerializeField] float leapStart = 0.25f;       // seconds after the attack starts when the feet leave the ground
    [SerializeField] float leapDuration = 0.45f;    // how long it stays in the air
    [SerializeField] float leapMaxDistance = 4.5f;  // farthest it will travel
    [SerializeField] float leapStopDistance = 1.0f; // how close to the player the leap ends

    [Header("Heavy Punches (Attack Kind = HeavyPunches): one punch per attack, picked at random")]
    [SerializeField] HeavyPunch[] punches = DefaultPunches();
    [SerializeField] float comboWarnTime = 0.4f;    // orange warning before the punch starts
    [SerializeField] float punchStepSpeed = 6f;     // how fast it steps toward the player while winding up
    [SerializeField] float punchStopDistance = 1.2f;
    [SerializeField] float punchAngle = 75f;        // how far off-center the player can be and still get hit

    [Header("Reactions (seconds)")]
    [SerializeField] float lightStunTime = 0.45f;     // head hits (kept short so combos can chain)
    [SerializeField] float bodyStunTime = 0.55f;
    [SerializeField] float heavyBodyStunTime = 0.9f;  // rib kick
    [SerializeField] float dizzyTime = 2.2f;          // heavy head hit + dizzy, until it recovers (any hit breaks it early)
    [SerializeField] float downTime = 1.6f;           // launched (counter, crescent kick): time lying before getting up
    [SerializeField] float sweepDownTime = 3f;        // leg sweep: time lying before getting up (the stomp window)
    [SerializeField] float getUpEndProgress = 0.9f;   // get-up counts as finished at this point of the clip

    [Header("Stomp")]
    [SerializeField] float stompableAfter = 0.5f;     // lying time before it can be stomped (let the fall finish)
    [SerializeField] float stompExtendTime = 1.0f;    // the stomp keeps it down at least this much longer (so its reaction can play out)

    public bool CanBeCountered { get; private set; }
    public bool CanBeStomped { get; private set; }
    public string CurrentCounterId { get; private set; } = "";   // which counter answers the attack in progress

    CharacterController controller;
    Health health;
    EnemyAnimator enemyAnimator;
    PlayerHealth player;
    State state = State.Approach;
    Coroutine routine;
    bool holdingToken;
    float attackTimer;
    float circleDir = 1f;
    float flipTimer;
    float downTimer;
    bool stomped;   // a downed enemy can only be stomped once per knockdown
    int lastPunch = -1;

    // Every active enemy, so each one can keep its distance from the others without searching the scene
    static readonly List<EnemyAI> all = new List<EnemyAI>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetRegistry()
    {
        all.Clear();
        nextSpawnId = 0;
    }

    static int nextSpawnId;   // gives each enemy a unique number, used to break exact-overlap ties
    int spawnId;

    static HeavyPunch[] DefaultPunches() => new[]
    {
        new HeavyPunch { name = "Right Punch",         animState = "HeavyRight",   hitTime = 0.60f, recover = 0.40f, damage = 12f, reach = 1.7f, knockDown = false },
        new HeavyPunch { name = "Left Punch",          animState = "HeavyLeft",    hitTime = 0.55f, recover = 0.45f, damage = 12f, reach = 1.7f, knockDown = false },
        new HeavyPunch { name = "Charged Right Punch", animState = "HeavyCharged", hitTime = 1.10f, counterWindow = 0.60f, recover = 0.60f, damage = 25f, reach = 1.9f, knockDown = true, knockback = 12f },
    };

    void Awake()
    {
        controller = GetComponent<CharacterController>();
        health = GetComponent<Health>();
        enemyAnimator = GetComponent<EnemyAnimator>();
        spawnId = nextSpawnId++;

        if (punches == null || punches.Length == 0) punches = DefaultPunches();
    }

    void OnEnable()
    {
        health.OnDamaged += OnHurt;
        all.Add(this);
    }

    void OnDisable()
    {
        health.OnDamaged -= OnHurt;
        all.Remove(this);
    }

    void OnDestroy() => ReleaseToken();

    void Start()
    {
        player = FindAnyObjectByType<PlayerHealth>();
        if (player == null)
            Debug.LogWarning("EnemyAI: no PlayerHealth found. Add it to the Player object.");
    }

    void Update()
    {
        if (player == null || health.IsDead) return;

        Vector3 toPlayer = player.transform.position - transform.position;
        toPlayer.y = 0f;
        float dist = toPlayer.magnitude;
        Vector3 dir = dist > 0.01f ? toPlayer / dist : transform.forward;

        if (state == State.Approach)
        {
            FaceDirection(dir);
            Vector3 move = dir * moveSpeed + SeparationFromOthers();
            controller.Move(Vector3.ClampMagnitude(move, moveSpeed + separationStrength) * Time.deltaTime);
            if (dist <= ringDistance) EnterCircle();
        }
        else if (state == State.Circle)
        {
            FaceDirection(dir);

            flipTimer -= Time.deltaTime;
            if (flipTimer <= 0f)
            {
                circleDir = -circleDir;
                flipTimer = Random.Range(2f, 5f);
            }

            // Sideways around the player, nudged in/out to hold the ring distance
            Vector3 tangent = new Vector3(-dir.z, 0f, dir.x) * circleDir;
            float radial = Mathf.Clamp(dist - ringDistance, -1f, 1f);
            Vector3 move = Vector3.ClampMagnitude(tangent * circleSpeed + dir * radial * moveSpeed, moveSpeed)
                         + SeparationFromOthers();
            controller.Move(Vector3.ClampMagnitude(move, moveSpeed + separationStrength) * Time.deltaTime);

            if (dist > ringDistance + 3f) state = State.Approach;

            attackTimer -= Time.deltaTime;
            if (attackTimer <= 0f) TryStartAttack(dist);
        }
    }

    void EnterCircle()
    {
        state = State.Circle;
        circleDir = Random.value < 0.5f ? -1f : 1f;
        flipTimer = Random.Range(2f, 5f);
        attackTimer = Random.Range(attackDelayMin, attackDelayMax);
    }

    // A velocity (m/s) that pushes this enemy away from nearby enemies, with a sideways slide so two enemies
    // heading for the same spot go around each other instead of jamming. Zero when nobody is close.
    Vector3 SeparationFromOthers()
    {
        Vector3 push = Vector3.zero;
        for (int i = 0; i < all.Count; i++)
        {
            EnemyAI other = all[i];
            if (other == null || other == this || other.health.IsDead) continue;

            Vector3 away = transform.position - other.transform.position;
            away.y = 0f;
            float d = away.magnitude;
            if (d >= separationRadius) continue;

            // Exactly on top of each other: split in opposite directions
            Vector3 awayDir = d > 0.01f ? away / d : (spawnId < other.spawnId ? transform.right : -transform.right);
            float weight = 1f - d / separationRadius;
            Vector3 swirl = new Vector3(-awayDir.z, 0f, awayDir.x) * separationSwirl;
            push += (awayDir + swirl) * weight;
        }
        return Vector3.ClampMagnitude(push, 1f) * separationStrength;
    }

    void TryStartAttack(float dist)
    {
        attackTimer = 0.5f; // if we can't attack right now, try again soon
        if (player.IsDead || dist > maxAttackStartDistance) return;
        if (!AttackTokens.TryAcquire()) return;

        holdingToken = true;
        state = State.Attack;
        routine = StartCoroutine(attackKind == AttackKind.HeavyPunches ? HeavyAttackRoutine() : AttackRoutine());
    }

    // ---------- Light kick ----------

    IEnumerator AttackRoutine()
    {
        CurrentCounterId = lightCounterId;
        if (enemyAnimator != null) enemyAnimator.PlayAttack();
        health.SetTint(telegraphColor);

        float total = telegraphTime + strikeTime;
        float t = 0f;
        bool windowOpen = false;
        bool leapStarted = false;
        bool hit = false;
        Vector3 leapDir = transform.forward;
        float leapDist = 0f;
        float leapMoved = 0f;

        while (t < total)
        {
            t += Time.deltaTime;

            // Face the player until the leap starts, then stay locked on that direction
            if (!leapStarted)
            {
                FaceDirection(FlatDirToPlayer());
                if (t >= leapStart)
                {
                    leapStarted = true;
                    Vector3 to = player.transform.position - transform.position;
                    to.y = 0f;
                    float dist = to.magnitude;
                    leapDir = dist > 0.01f ? to / dist : transform.forward;
                    leapDist = Mathf.Clamp(dist - leapStopDistance, 0f, leapMaxDistance);
                    transform.rotation = Quaternion.LookRotation(leapDir);
                }
            }

            // Leap: eased forward travel while the enemy is in the air
            if (leapStarted && leapMoved < leapDist)
            {
                float p = Mathf.Clamp01((t - leapStart) / leapDuration);
                float target = leapDist * Mathf.SmoothStep(0f, 1f, p);
                float step = target - leapMoved;
                if (step > 0f)
                {
                    controller.Move(leapDir * step);
                    leapMoved += step;
                }
            }

            // Counter window: yellow
            if (!windowOpen && t >= telegraphTime - counterWindow)
            {
                windowOpen = true;
                CanBeCountered = true;
                health.SetTint(counterColor);
            }

            // The kick can connect from the end of the telegraph onward
            if (!hit && t >= telegraphTime) hit = TryHitPlayer();

            yield return null;
        }

        // Recovery: open for a normal counterattack
        CanBeCountered = false;
        health.ClearTint();
        yield return new WaitForSeconds(recoveryTime);

        ReleaseToken();
        routine = null;
        EnterCircle();
    }

    // A landed kick throws the player back and knocks them down
    bool TryHitPlayer()
    {
        Vector3 center = transform.position + Vector3.up + transform.forward * hitReach;
        foreach (Collider col in Physics.OverlapSphere(center, hitRadius))
        {
            PlayerHealth p = col.GetComponentInParent<PlayerHealth>();
            if (p != null)
            {
                Vector3 away = p.transform.position - transform.position;
                away.y = 0f;
                away = away.sqrMagnitude > 0.001f ? away.normalized : transform.forward;

                p.TakeDamage(damage, away * playerKnockback, true);
                return true;
            }
        }
        return false;
    }

    // ---------- Heavy punches ----------

    // A random punch, but never the same one twice in a row
    int PickPunch()
    {
        if (punches.Length == 1) return 0;

        int i;
        do { i = Random.Range(0, punches.Length); } while (i == lastPunch);
        lastPunch = i;
        return i;
    }

    IEnumerator HeavyAttackRoutine()
    {
        HeavyPunch punch = punches[PickPunch()];

        // Warning: orange glow while the enemy gets ready
        health.SetTint(telegraphColor);
        float t = 0f;
        while (t < comboWarnTime)
        {
            t += Time.deltaTime;
            FaceDirection(FlatDirToPlayer());
            yield return null;
        }

        // The punch starts; its counter is announced to the player
        CurrentCounterId = string.IsNullOrEmpty(punch.counterId) ? punch.animState : punch.counterId;
        enemyAnimator.PlayState(punch.animState, 0.1f);

        // Wind-up: keep facing and stepping toward the player; the counter window (yellow) opens before impact.
        // A punch can have its own window (the slow charged punch opens it early, during the pull-back).
        float window = punch.counterWindow > 0f ? punch.counterWindow : counterWindow;
        window = Mathf.Min(window, punch.hitTime);
        t = 0f;
        bool windowOpen = false;
        while (t < punch.hitTime)
        {
            t += Time.deltaTime;

            if (t < punch.hitTime - 0.12f) FaceDirection(FlatDirToPlayer());   // aim locks just before impact
            StepTowardPlayer();

            if (!windowOpen && t >= punch.hitTime - window)
            {
                windowOpen = true;
                CanBeCountered = true;
                health.SetTint(counterColor);
            }
            yield return null;
        }

        // Impact
        CanBeCountered = false;
        health.ClearTint();
        TryHitPlayerWithPunch(punch);

        yield return new WaitForSeconds(punch.recover);
        enemyAnimator.EndReaction();
        yield return new WaitForSeconds(recoveryTime);

        ReleaseToken();
        routine = null;
        EnterCircle();
    }

    void StepTowardPlayer()
    {
        Vector3 to = player.transform.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;
        if (d > punchStopDistance)
            controller.Move(to / d * Mathf.Min(punchStepSpeed * Time.deltaTime, d - punchStopDistance));
    }

    void TryHitPlayerWithPunch(HeavyPunch punch)
    {
        Vector3 to = player.transform.position - transform.position;
        to.y = 0f;
        float d = to.magnitude;

        if (d > punch.reach) return;
        if (d > 0.01f && Vector3.Angle(transform.forward, to) > punchAngle) return;

        Vector3 away = d > 0.01f ? to / d : transform.forward;
        player.TakeDamage(punch.damage, away * punch.knockback, punch.knockDown);
    }

    // ---------- Reactions ----------

    void OnHurt()
    {
        HitType type = health.LastHitType;

        if (!health.IsDead)
        {
            // While knocked down, normal hits are ignored
            if (state == State.Down) return;

            // Armor: light hits hurt but don't interrupt an attack
            if (armorDuringAttack && state == State.Attack && (type == HitType.Head || type == HitType.Body)) return;
        }

        // Interrupt whatever the enemy was doing
        if (routine != null) StopCoroutine(routine);
        routine = null;
        CanBeCountered = false;
        CanBeStomped = false;
        CurrentCounterId = "";
        ReleaseToken();
        health.ClearTint();
        health.IsDown = false;

        if (health.IsDead) return;

        switch (type)
        {
            case HitType.Launch:    routine = StartCoroutine(DownRoutine(downTime, HitType.Launch)); break;
            case HitType.KnockDown: routine = StartCoroutine(DownRoutine(sweepDownTime, HitType.KnockDown)); break;
            case HitType.HeavyHead: routine = StartCoroutine(DizzyRoutine()); break;
            default:                routine = StartCoroutine(StunRoutine(type)); break;
        }
    }

    IEnumerator StunRoutine(HitType type)
    {
        state = State.Stunned;
        enemyAnimator.PlayReaction(type);

        float time = type == HitType.HeavyBody ? heavyBodyStunTime
                   : type == HitType.Body ? bodyStunTime
                   : lightStunTime;
        yield return new WaitForSeconds(time);

        if (type == HitType.HeavyBody) enemyAnimator.EndReaction();   // that reaction is played by name, so blend out by hand

        routine = null;
        EnterCircle();
    }

    IEnumerator DizzyRoutine()
    {
        state = State.Dizzy;
        enemyAnimator.PlayReaction(HitType.HeavyHead); // plays the heavy hit, then loops the dizzy clip

        yield return new WaitForSeconds(dizzyTime);

        enemyAnimator.PlayRecover();
        routine = null;
        EnterCircle();
    }

    // fallReaction: Launch = the normal fall (counters, crescent kick), KnockDown = the leg sweep's own fall
    IEnumerator DownRoutine(float lyingTime, HitType fallReaction)
    {
        state = State.Down;
        health.IsDown = true;
        CanBeStomped = false;
        stomped = false;
        downTimer = lyingTime;
        enemyAnimator.PlayReaction(fallReaction);

        // Lie there. Once the fall has settled, the player may stomp (once; the stomp extends the time).
        // If a stomp reaction is still playing when the time runs out, let it finish before getting up.
        float elapsed = 0f;
        float reactionWait = 0f;
        while (downTimer > 0f || (enemyAnimator.IsPlayingStompReaction && reactionWait < 3f))
        {
            float dt = Time.deltaTime;
            elapsed += dt;
            downTimer -= dt;
            reactionWait = downTimer > 0f ? 0f : reactionWait + dt;
            CanBeStomped = !stomped && elapsed >= stompableAfter;
            yield return null;
        }

        CanBeStomped = false;
        enemyAnimator.PlayGetUp();

        // Wait for the get-up clip to actually start...
        float wait = 0f;
        while (!enemyAnimator.IsInState("GetUp") && wait < 1f)
        {
            wait += Time.deltaTime;
            yield return null;
        }

        // ...and then to (nearly) finish, so the enemy never acts while still on the ground
        wait = 0f;
        while (enemyAnimator.IsInState("GetUp") && enemyAnimator.CurrentStateProgress < getUpEndProgress && wait < 5f)
        {
            wait += Time.deltaTime;
            yield return null;
        }

        health.IsDown = false;
        routine = null;
        EnterCircle();
    }

    // Called by the player's stomp (also on a killing stomp): uses up the enemy's one stomp, keeps it on the ground
    // a little longer, and plays the stomp reaction once the hit pause (real seconds) is over
    public void OnStomped(float reactionDelay = 0f)
    {
        stomped = true;          // that was its one stomp: no prompt, no second stomp, until it has gotten up and been knocked down again
        CanBeStomped = false;
        downTimer = Mathf.Max(downTimer, stompExtendTime);
        if (state != State.Down) return;

        if (reactionDelay > 0f) StartCoroutine(StompReactionAfter(reactionDelay));
        else enemyAnimator.PlayStompReaction();
    }

    IEnumerator StompReactionAfter(float delay)
    {
        yield return new WaitForSecondsRealtime(delay);
        enemyAnimator.PlayStompReaction();
    }

    // ---------- Helpers ----------

    void ReleaseToken()
    {
        if (!holdingToken) return;
        holdingToken = false;
        AttackTokens.Release();
    }

    Vector3 FlatDirToPlayer()
    {
        Vector3 d = player.transform.position - transform.position;
        d.y = 0f;
        return d.sqrMagnitude > 0.001f ? d.normalized : transform.forward;
    }

    void FaceDirection(Vector3 dir)
    {
        if (dir.sqrMagnitude < 0.001f) return;
        transform.rotation = Quaternion.RotateTowards(
            transform.rotation, Quaternion.LookRotation(dir), turnSpeed * Time.deltaTime);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.red;
        Gizmos.DrawWireSphere(transform.position + Vector3.up + transform.forward * hitReach, hitRadius);
    }
}