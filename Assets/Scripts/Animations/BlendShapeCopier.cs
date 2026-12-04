
using UnityEngine;

public class BlendShapeCopier : MonoBehaviour
{
    [Header("Source")]
    public SkinnedMeshRenderer source;

    [Header("Targets")]
    public SkinnedMeshRenderer target1;
    public SkinnedMeshRenderer target2;

    private int[] target1Map;
    private int[] target2Map;

    void Start()
    {
        if (source == null)
            return;

        if (target1 != null)
            target1Map = BuildBlendShapeMap(target1);

        if (target2 != null)
            target2Map = BuildBlendShapeMap(target2);
    }

    void LateUpdate()
    {
        if (source == null)
            return;

        CopyBlendShapes(target1, target1Map);
        CopyBlendShapes(target2, target2Map);
    }

    int[] BuildBlendShapeMap(SkinnedMeshRenderer target)
    {
        int[] map = new int[source.sharedMesh.blendShapeCount];

        for (int i = 0; i < map.Length; i++)
        {
            string shapeName = source.sharedMesh.GetBlendShapeName(i);
            map[i] = target.sharedMesh.GetBlendShapeIndex(shapeName);

            if (map[i] < 0)
                Debug.LogWarning("Missing blend shape on " + target.name + ": " + shapeName);
        }

        return map;
    }

    void CopyBlendShapes(SkinnedMeshRenderer target, int[] map)
    {
        if (target == null || map == null)
            return;

        for (int i = 0; i < map.Length; i++)
        {
            if (map[i] >= 0)
            {
                float weight = source.GetBlendShapeWeight(i);
                target.SetBlendShapeWeight(map[i], weight);
            }
        }
    }
}
