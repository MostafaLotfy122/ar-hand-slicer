using UnityEngine;

/// <summary>
/// The game lives in the scene Assets/Scenes/Game.unity (GameManager object, Canvas, sabers,
/// camera background, Target prefab). Nothing is created here any more: if a scene without a
/// GameManager is played, this only explains how to get the game scene.
/// </summary>
public static class GameBootstrap
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Check()
    {
        if (Object.FindAnyObjectByType<GameManager>() != null) return;
        Debug.LogWarning("[AR Hand Slicer] This scene has no GameManager. Open Assets/Scenes/Game.unity " +
                         "(or run the menu 'AR Slicer/Build Scene' to rebuild it) and press Play.");
    }
}
