using UnityEngine;
using UnityEngine.XR;

// Created automatically on Android; no scene or CameraRig attachment is needed.
public sealed class QuestFoveation : MonoBehaviour
{
    private OVRManager appliedTo;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Bootstrap()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        var settings = new GameObject("Quest Foveation");
        DontDestroyOnLoad(settings);
        settings.AddComponent<QuestFoveation>();
#endif
    }

    private void Update()
    {
        // Wait for XR and the scene's OVRManager before calling the native API.
        var manager = OVRManager.instance;
        if (manager == null || !OVRManager.OVRManagerinitialized || !XRSettings.isDeviceActive)
        {
            appliedTo = null;
            return;
        }

        if (appliedTo == manager)
            return;

        // With dynamic adjustment enabled, Medium is the maximum foveation level.
        OVRManager.foveatedRenderingLevel = OVRManager.FoveatedRenderingLevel.Medium;
        OVRManager.useDynamicFoveatedRendering = true;

        appliedTo = manager;
    }

    private void OnApplicationFocus(bool focused)
    {
        if (focused)
            appliedTo = null;
    }
}
