using UnityEngine;

/// <summary>Visual feedback: the cube splits along the swipe, plus shards. Pure physics debris.</summary>
public static class SliceEffects
{
    public static void Slice(Vector3 pos, float size, Color color, Vector2 swipeDir)
    {
        if (swipeDir.sqrMagnitude < 1e-6f) swipeDir = Vector2.down;
        swipeDir.Normalize();
        // local +y follows the blade, the two halves separate along local x
        float angle = Mathf.Atan2(swipeDir.y, swipeDir.x) * Mathf.Rad2Deg - 90f;
        var rot = Quaternion.Euler(0, 0, angle);
        Vector3 perp = rot * Vector3.right;

        for (int s = -1; s <= 1; s += 2)
        {
            var half = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(half.GetComponent<Collider>());
            half.transform.SetPositionAndRotation(pos + perp * (s * size * 0.27f), rot);
            half.transform.localScale = new Vector3(size * 0.48f, size, size);
            half.GetComponent<Renderer>().material.color = color;
            var rb = half.AddComponent<Rigidbody>();
            SetVelocity(rb, perp * (s * 4f) + (Vector3)(swipeDir * 3f) + Vector3.forward * 2f);
            rb.angularVelocity = Random.insideUnitSphere * 8f;
            Object.Destroy(half, 1.5f);
        }
        Burst(pos, Color.Lerp(color, Color.white, 0.5f), 10, 6f);
    }

    public static void Burst(Vector3 pos, Color color, int count, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            var shard = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Object.Destroy(shard.GetComponent<Collider>());
            shard.transform.position = pos;
            shard.transform.localScale = Vector3.one * Random.Range(0.08f, 0.18f);
            shard.GetComponent<Renderer>().material.color = color;
            var rb = shard.AddComponent<Rigidbody>();
            SetVelocity(rb, Random.onUnitSphere * speed);
            rb.angularVelocity = Random.insideUnitSphere * 15f;
            Object.Destroy(shard, 0.8f);
        }
    }

    static void SetVelocity(Rigidbody rb, Vector3 v)
    {
#if UNITY_6000_0_OR_NEWER
        rb.linearVelocity = v;
#else
        rb.velocity = v;
#endif
    }
}
