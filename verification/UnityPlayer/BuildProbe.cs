using System;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildProbe
{
    public static void Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const string location = "Assets/Probe.unity";
        if (!EditorSceneManager.SaveScene(scene, location)) throw new Exception("Failed to save temporary scene.");
        PlayerSettings.companyName = "NpcAutonomyKit";
        PlayerSettings.productName = "NpcPortCheck";
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { location },
            locationPathName = "../Build/NpcPortCheck.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        Debug.Log("UNITY_BUILD " + report.summary.result);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Test player build failed");
    }
}
