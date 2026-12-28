using System.IO;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.PackageManager;
using UnityEditor.UnityLinker;

namespace Npc.Unity
{
    // A UPM tarball is resolved into the package cache, outside Assets.
    internal sealed class NpcLinker : IUnityLinkerProcessor
    {
        public int callbackOrder => 0;

        public string GenerateAdditionalLinkXmlFile(BuildReport report, UnityLinkerBuildPipelineData data)
        {
            string root = PackageInfo.FindForAssembly(typeof(NpcLinker).Assembly).resolvedPath;
            return Path.Combine(root, "Runtime", "link.xml");
        }
    }
}
