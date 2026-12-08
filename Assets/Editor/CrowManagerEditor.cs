using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(CrowdManager))]
public class CrowdManagerEditor : Editor
{
    public override void OnInspectorGUI()
    {
        DrawDefaultInspector();

        CrowdManager crowdManager = (CrowdManager)target;

        GUILayout.Space(10);

        if (GUILayout.Button("Reset Agents"))
        {
            Debug.Log("Resetting agents...");
        }
    }
}