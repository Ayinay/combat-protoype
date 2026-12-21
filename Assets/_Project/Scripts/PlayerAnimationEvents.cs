using UnityEngine;

// Lives on the character model (next to the Animator). Receives events placed inside animation clips.
public class PlayerAnimationEvents : MonoBehaviour
{
    PlayerCombat combat;

    void Awake() => combat = GetComponentInParent<PlayerCombat>();

    // Called by the "OnHitFrame" event in attack clips
    public void OnHitFrame()
    {
        if (combat != null) combat.OnAnimationHit();
    }
}