using UnityEngine;

/// <summary>
/// Shows the mirrored webcam frame (streamed by the tracker) on a quad that fills the far
/// end of the camera frustum, so the virtual targets appear over the real scene.
/// The quad is a scene object (child of the Main Camera) assigned in the Inspector.
/// </summary>
public class ARBackground : MonoBehaviour
{
    public bool show = true;
    public float distance = 60f;
    [Range(0f, 1f)] public float brightness = 0.7f;
    [Tooltip("Quad (child of the Main Camera) that displays the webcam picture")]
    public Renderer backgroundQuad;

    HandTrackingReceiver receiver;
    Material mat;

    void Start()
    {
        receiver = GetComponent<HandTrackingReceiver>();
        if (backgroundQuad != null) mat = backgroundQuad.material;   // instance, so the asset is not changed
    }

    void LateUpdate()
    {
        var cam = Camera.main;
        if (cam == null || backgroundQuad == null) return;
        bool visible = show && receiver != null && receiver.VideoTexture != null && receiver.Connected;
        if (backgroundQuad.gameObject.activeSelf != visible) backgroundQuad.gameObject.SetActive(visible);
        if (!visible) return;

        mat.mainTexture = receiver.VideoTexture;
        mat.color = new Color(brightness, brightness, brightness, 1f);
        float h = 2f * distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        var t = backgroundQuad.transform;
        t.localPosition = new Vector3(0, 0, distance);
        t.localRotation = Quaternion.identity;
        t.localScale = new Vector3(h * cam.aspect, h, 1f);
    }
}
