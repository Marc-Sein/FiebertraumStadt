// Oeffnet die FiebertraumStadt-Szene automatisch im Editor (nicht im Batch-Modus).
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

static class FeverDreamAutoOpen
{
    const string ScenePath = "Assets/Scenes/FebertraumStadt.unity";

    [InitializeOnLoadMethod]
    static void AutoOpen()
    {
        if (Application.isBatchMode) return;
        EditorApplication.delayCall += TryOpen;
    }

    [MenuItem("Fiebertraum/Szene oeffnen")]
    public static void OpenNow()
    {
        EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
        Debug.Log("[AutoOpen] Szene manuell geoeffnet");
    }

    static void TryOpen()
    {
        try
        {
            if (EditorSceneManager.GetActiveScene().path == ScenePath) return;
            EditorSceneManager.OpenScene(ScenePath, OpenSceneMode.Single);
            Debug.Log("[AutoOpen] Szene geoeffnet: " + ScenePath);
        }
        catch (System.Exception e)
        {
            Debug.Log("[AutoOpen] Fehler: " + e.Message);
        }
    }
}