using System;
using System.IO;
using Npc.Engine;
using Npc.Unity;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildComponent
{
    public static void Run()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        var go = new GameObject("Inspector");
        var actor = go.AddComponent<AutonomousNpc>();
        actor.SecondsPerTick = 0;
        actor.Profile = new ActorConfig {
            Game = "Cafe", Id = "owner", Personality = "신중함",
            Need = "hunger", InitialNeed = 40, RisePerTick = 5,
            Memories = new[] { new MemoryConfig { Partner = "guest", TrustDelta = -20 } },
            Actions = new[] {
                new ActionConfig { Id = "serve", Priority = 30, Target = "pot", Partner = "guest" },
                new ActionConfig { Id = "eat", Priority = 15, Relief = 60 }
            }
        };
        actor.Board = go.AddComponent<NpcBoard>();
        go.AddComponent<ComponentProbe>();
        var fields = new SerializedObject(actor);
        fields.FindProperty("Profile.Actions.Array.data[1].NeedsConsent").boolValue = true;
        fields.FindProperty("Profile.Memories.Array.data[0].TrustDelta").intValue = -25;
        fields.ApplyModifiedPropertiesWithoutUndo();
        const string location = "Assets/Component.unity";
        if (!EditorSceneManager.SaveScene(scene, location)) throw new Exception("Could not save scene");
        var target = EditorUserBuildSettings.activeBuildTarget;
        var group = BuildPipeline.GetBuildTargetGroup(target);
        if (!BuildPipeline.IsBuildTargetSupported(group, target)) throw new Exception("Missing target module " + target);
        var named = NamedBuildTarget.FromBuildTargetGroup(group);
        bool aot = Array.IndexOf(Environment.GetCommandLineArgs(), "-npcIl2cpp") >= 0;
        if (aot) PlayerSettings.SetScriptingBackend(named, ScriptingImplementation.IL2CPP);
        else PlayerSettings.SetScriptingBackend(named, ScriptingImplementation.Mono2x);
        if (target == BuildTarget.WebGL) PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
        if (target == BuildTarget.Android) PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
        PlayerSettings.companyName = "NpcAutonomyKit";
        PlayerSettings.productName = "ComponentCheck";
        PlayerSettings.SetApplicationIdentifier(named, "com.cianjs.npccomponentcheck");
        var backend = PlayerSettings.GetScriptingBackend(named);
        if (aot && backend != ScriptingImplementation.IL2CPP) throw new Exception("Expected IL2CPP");
        string file = target switch {
            BuildTarget.StandaloneWindows64 => "Component.exe",
            BuildTarget.StandaloneLinux64 => "Component.x86_64",
            BuildTarget.StandaloneOSX => "Component.app",
            BuildTarget.Android => "Component.apk",
            BuildTarget.iOS => "iOS",
            BuildTarget.WebGL => "Web",
            _ => throw new Exception("Unknown build target " + target)
        };
        var result = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { location }, locationPathName = Path.Combine("../Build", file),
            target = target, options = BuildOptions.None
        });
        if (result.summary.result != BuildResult.Succeeded) throw new Exception("Build failure");
        Debug.Log($"NPC_BUILD_PASS target={target} backend={backend} bytes={result.summary.totalSize}");
    }
}
