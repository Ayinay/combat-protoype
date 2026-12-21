using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    public static CameraFollow Instance { get; private set; }

    [SerializeField] Transform target;
    [SerializeField] Vector3 offset = new Vector3(0, 8, -8);
    [SerializeField] float smoothTime = 0.15f;
    [SerializeField] float lockFraction = 0.35f;   // how far the camera shifts toward the locked target (0 = none, 0.5 = midpoint)

    Transform lockTarget;
    Vector3 basePosition;
    Vector3 velocity;
    float shakeMagnitude, shakeDuration, shakeTimer;

    void Awake()
    {
        Instance = this;
        basePosition = transform.position;
    }

    public void SetLockTarget(Transform t) => lockTarget = t;

    public void Shake(float magnitude, float duration)
    {
        shakeMagnitude = magnitude;
        shakeDuration = duration;
        shakeTimer = duration;
    }

    void LateUpdate()
    {
        // Frame the player, shifted toward the locked target if there is one
        Vector3 focus = target.position;
        if (lockTarget != null) focus = Vector3.Lerp(target.position, lockTarget.position, lockFraction);

        basePosition = Vector3.SmoothDamp(basePosition, focus + offset, ref velocity, smoothTime);

        Vector3 shake = Vector3.zero;
        if (shakeTimer > 0f)
        {
            shakeTimer -= Time.unscaledDeltaTime;
            float fade = Mathf.Clamp01(shakeTimer / shakeDuration);
            shake = Random.insideUnitSphere * shakeMagnitude * fade;
        }

        transform.position = basePosition + shake;
        transform.LookAt(focus + Vector3.up);
    }
}