using UnityEngine;

public enum CutDir { Up, Down, Left, Right, Any }
public enum HitResult { Hit, WrongDirection, WrongHand, Miss }

/// <summary>One note of the beatmap.</summary>
public struct Note
{
    public float beat;
    public HandSide hand;
    public CutDir dir;
    public int col, row;
}

/// <summary>
/// A flying target cube. Its depth is a pure function of the song clock, so it reaches the
/// saber plane (z = 0) exactly on its beat regardless of frame rate.
/// </summary>
public class Target : MonoBehaviour
{
    public int id;
    public Note note;
    public double hitTime;          // song time at which the target is on the saber plane
    public Vector3 lanePos;         // x, y on the saber plane
    public float size = 1.1f;
    public bool resolved;

    static Mesh arrowMesh, dotMesh;
    static Material unlitMat;

    public static Vector2 DirVector(CutDir d)
    {
        switch (d)
        {
            case CutDir.Up: return Vector2.up;
            case CutDir.Down: return Vector2.down;
            case CutDir.Left: return Vector2.left;
            case CutDir.Right: return Vector2.right;
            default: return Vector2.zero;
        }
    }

    [Tooltip("Child that shows the arrow / dot on the front face")]
    public MeshFilter marker;

    /// <summary>Spawn a cube from the Target prefab (Assets/Prefabs/Target.prefab).</summary>
    public static Target Spawn(Target prefab, Material handMaterial, int id, Note note, double hitTime, Vector3 lanePos, float size)
    {
        if (prefab == null) return Create(id, note, hitTime, lanePos, size);
        var t = Instantiate(prefab);
        t.name = $"Target {id} ({note.hand} {note.dir})";
        t.transform.localScale = Vector3.one * size;
        var r = t.GetComponent<Renderer>();
        if (r != null && handMaterial != null) r.sharedMaterial = handMaterial;
        t.id = id; t.note = note; t.hitTime = hitTime; t.lanePos = lanePos; t.size = size; t.resolved = false;
        EnsureMeshes();
        if (t.marker != null)
        {
            t.marker.sharedMesh = note.dir == CutDir.Any ? dotMesh : arrowMesh;
            t.marker.transform.localRotation = Quaternion.Euler(0, 0, MarkerAngle(note.dir));
        }
        return t;
    }

    static float MarkerAngle(CutDir d)
    {
        switch (d)
        {
            case CutDir.Left: return 90;
            case CutDir.Down: return 180;
            case CutDir.Right: return -90;
            default: return 0;
        }
    }

    /// <summary>Fallback when no prefab is assigned: builds the cube in code.</summary>
    public static Target Create(int id, Note note, double hitTime, Vector3 lanePos, float size)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = $"Target {id} ({note.hand} {note.dir})";
        Object.Destroy(go.GetComponent<Collider>());
        go.transform.localScale = Vector3.one * size;
        go.GetComponent<Renderer>().material.color = SwipeTracker.HandColor(note.hand);

        var t = go.AddComponent<Target>();
        t.id = id; t.note = note; t.hitTime = hitTime; t.lanePos = lanePos; t.size = size;

        // direction marker on the face that looks at the camera
        EnsureMeshes();
        var marker = new GameObject("Marker");
        marker.transform.SetParent(go.transform, false);
        marker.transform.localPosition = new Vector3(0, 0, -0.51f);
        float angle = 0;
        switch (note.dir)
        {
            case CutDir.Up: angle = 0; break;
            case CutDir.Left: angle = 90; break;
            case CutDir.Down: angle = 180; break;
            case CutDir.Right: angle = -90; break;
        }
        marker.transform.localRotation = Quaternion.Euler(0, 0, angle);
        marker.AddComponent<MeshFilter>().sharedMesh = note.dir == CutDir.Any ? dotMesh : arrowMesh;
        marker.AddComponent<MeshRenderer>().sharedMaterial = unlitMat;
        return t;
    }

    static void EnsureMeshes()
    {
        if (unlitMat == null) unlitMat = new Material(Shader.Find("Sprites/Default")) { color = Color.white };
        if (arrowMesh == null)
        {
            // chevron-like triangle pointing towards +y (the cut direction)
            arrowMesh = new Mesh { name = "Arrow" };
            arrowMesh.vertices = new[] { new Vector3(-0.35f, -0.05f, 0), new Vector3(0, 0.3f, 0), new Vector3(0.35f, -0.05f, 0) };
            arrowMesh.triangles = new[] { 0, 1, 2 };
            arrowMesh.RecalculateBounds();
        }
        if (dotMesh == null)
        {
            dotMesh = new Mesh { name = "Dot" };
            float r = 0.15f;
            dotMesh.vertices = new[] { new Vector3(-r, -r, 0), new Vector3(-r, r, 0), new Vector3(r, r, 0), new Vector3(r, -r, 0) };
            dotMesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            dotMesh.RecalculateBounds();
        }
    }

    /// <summary>Place the cube for the given song time. speed is in world units per second.</summary>
    public void UpdatePosition(double songTime, float speed)
    {
        float z = (float)(hitTime - songTime) * speed;
        transform.position = new Vector3(lanePos.x, lanePos.y, z);
        // small spin-in while far away, square to the camera when close
        float spin = Mathf.Clamp01(z / 20f) * 180f;
        transform.rotation = Quaternion.Euler(spin * 0.3f, spin, 0);
    }
}
