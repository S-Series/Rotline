using UnityEngine;

// Both presentations are saved and editable; no authored sprite/color is overwritten.
public sealed class AlphaPlayerPresentation : MonoBehaviour
{
    [SerializeField] private SpriteRenderer regularBody;
    [SerializeField] private SpriteRenderer alphaBody;
    private void Start()
    {
        if (alphaBody != null) alphaBody.enabled = AlphaSession.Active;
        if (regularBody != null && AlphaSession.Active) regularBody.enabled = false;
    }
}
