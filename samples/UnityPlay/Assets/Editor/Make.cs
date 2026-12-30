using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class Make
{
    public static void Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("Play").AddComponent<Demo>();
        EditorSceneManager.SaveScene(scene, "Assets/Main.unity");
        PlayerSettings.runInBackground = true;
        PlayerSettings.companyName = "NPC Autonomy Kit";
        PlayerSettings.productName = "Play Samples";
        PlayerSettings.colorSpace = ColorSpace.Gamma;
        PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
        PlayerSettings.defaultScreenWidth = 1280;
        PlayerSettings.defaultScreenHeight = 720;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { "Assets/Main.unity" },
            target = BuildTarget.StandaloneWindows64,
            locationPathName = Path.GetFullPath("../Player/Lantern.exe"),
            options = BuildOptions.None
        });
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Build failed " + report.summary.result);
        Debug.Log("BUILD_OK " + report.summary.totalSize);
    }
}
