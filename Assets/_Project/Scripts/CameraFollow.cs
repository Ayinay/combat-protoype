using UnityEngine;

public class CameraFollow : MonoBehaviour
{
    public static CameraFollow Instance { get; private set; }

    [SerializeField] Transform target;
    [SerializeField] Vector3 offset = new Vector3(0, 8, -8);
    [SerializeField] float smoothTime = 0.15f;

    Vector3 basePosition;
    Vector3 velocity;
    float shakeMagnitude, shakeDuration, shakeTimer;

    void Awake()
    {
        Instance = this;
        basePosition = transform.position;
    }

    public void Shake(float magnitude, float duration)
    {
        shakeMagnitude = magnitude;
        shakeDuration = duration;
        shakeTimer = duration;
    }

    void LateUpdate()
    {
        // Frame the player
        Vector3 focus = target.position;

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