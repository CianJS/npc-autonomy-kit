using System.IO;
using UnrealBuildTool;

public class NpcAutonomy : ModuleRules
{
    public NpcAutonomy(ReadOnlyTargetRules Target) : base(Target)
    {
        PCHUsage = PCHUsageMode.UseExplicitOrSharedPCHs;
        PublicDependencyModuleNames.AddRange(new[] { "Core", "CoreUObject", "Engine" });
        PrivateDependencyModuleNames.AddRange(new[] { "Json", "Projects" });

        string file;
        if (Target.Platform == UnrealTargetPlatform.Win64) file = "NpcAutonomyNative.dll";
        else if (Target.Platform == UnrealTargetPlatform.Linux) file = "libNpcAutonomyNative.so";
        else if (Target.Platform == UnrealTargetPlatform.Mac) file = "libNpcAutonomyNative.dylib";
        else throw new BuildException("Unsupported NPC Autonomy target.");

        string path = Path.Combine(PluginDirectory, "Binaries", "ThirdParty", Target.Platform.ToString(), file);
        if (!File.Exists(path))
            throw new BuildException("Missing " + file + ". Run Build-Native.ps1 on the target platform before building.");
        RuntimeDependencies.Add(path, StagedFileType.NonUFS);
    }
}
