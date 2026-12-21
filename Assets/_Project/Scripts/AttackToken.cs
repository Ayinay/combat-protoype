using UnityEngine;

public static class AttackTokens
{
    public static int MaxTokens = 1;                  // how many enemies may attack at the same time
    public static float CooldownAfterRelease = 1.2f;  // quiet time after an attack ends or is interrupted

    static int inUse;
    static float nextAllowedTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetTokens()
    {
        inUse = 0;
        nextAllowedTime = 0f;
    }

    public static bool TryAcquire()
    {
        if (inUse >= MaxTokens || Time.time < nextAllowedTime) return false;
        inUse++;
        return true;
    }

    public static void Release()
    {
        inUse = Mathf.Max(0, inUse - 1);
        nextAllowedTime = Time.time + CooldownAfterRelease;
    }
}