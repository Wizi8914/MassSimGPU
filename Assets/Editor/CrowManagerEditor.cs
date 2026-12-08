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

        if (GUILayout.Button("Start Agents"))
        {
            crowdManager.StartAgents();
        }

        GUILayout.BeginHorizontal();

        if (GUILayout.Button("Pause Simulation"))
        {
            crowdManager.PauseSimulation();
        }

        if (GUILayout.Button("Resume Simulation"))
        {
            crowdManager.ResumeSimulation();
        }

        GUILayout.EndHorizontal();

        if (GUILayout.Button("Clear Simulation"))
        {
            crowdManager.ClearSimulation();
        }
    }
}