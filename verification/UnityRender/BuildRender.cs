using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

public static class BuildRender
{
    // Vertex colour keeps each mesh to one draw, so extra passes load the GPU rather than the CPU.
    // Alpha selects the finish: 1 plain, 0.5 wood grain, 0 emissive.
    private const string CafeShader = @"Shader ""Npc/Cafe""
{
    SubShader
    {
        Tags { ""RenderType""=""Opaque"" }
        CGPROGRAM
        #pragma surface surf Standard addshadow nolightmap nodynlightmap nodirlightmap nofog
        #pragma target 3.0
        struct Input { float4 color : COLOR; float3 worldPos; };
        void surf(Input i, inout SurfaceOutputStandard o)
        {
            float wood = saturate(1 - abs(i.color.a - 0.5) * 4);
            float glow = step(i.color.a, 0.25);
            float3 p = i.worldPos;
            float grain = sin((p.y + p.z) * 55 + sin(p.x * 2.3 + p.z * 1.7) * 2.5) * 0.5 + 0.5;
            float3 c = i.color.rgb * lerp(1, 0.78 + 0.22 * grain, wood);
            o.Albedo = c * (1 - glow);
            o.Emission = c * glow * 1.5;
            o.Metallic = 0;
            o.Smoothness = lerp(0.2, 0.42, wood);
            o.Alpha = 1;
        }
        ENDCG
    }
}
";

    // Only drawn with -ResolveOnce. Averages the four samples of each pixel in linear light:
    // the sRGB source view decodes every sample on Load, and the sRGB target encodes the average on write.
    private const string ResolveShader = @"Shader ""Npc/Resolve""
{
    SubShader
    {
        Pass
        {
            Cull Off
            ZTest Always
            ZWrite Off
            Blend Off
            HLSLPROGRAM
            #pragma only_renderers d3d11
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            Texture2DMS<float4, 4> _Source;
            float4 vert(uint id : SV_VertexID) : SV_Position
            {
                return float4(id == 2 ? 3 : -1, id == 1 ? 3 : -1, 0, 1);
            }
            float4 frag(float4 position : SV_Position) : SV_Target
            {
                int2 pixel = int2(position.xy);
                return (_Source.Load(pixel, 0) + _Source.Load(pixel, 1) + _Source.Load(pixel, 2) + _Source.Load(pixel, 3)) * 0.25;
            }
            ENDHLSL
        }
    }
    Fallback Off
}
";

    private static Shader ImportShader(string name, string source)
    {
        string path = $"Assets/Resources/{name}.shader";
        File.WriteAllText(path, source);
        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
        var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
        if (shader == null || ShaderUtil.ShaderHasError(shader)) throw new Exception($"{name} shader did not compile.");
        return shader;
    }

    public static void Run()
    {
        Directory.CreateDirectory("Assets/Resources");
        ImportShader("Cafe", CafeShader);
        // The editor runs without a graphics device here, so compile the D3D11 stages explicitly.
        var resolve = ShaderUtil.GetShaderData(ImportShader("Resolve", ResolveShader)).GetSubshader(0).GetPass(0);
        foreach (var stage in new[] { UnityEditor.Rendering.ShaderType.Vertex, UnityEditor.Rendering.ShaderType.Fragment })
        {
            var compiled = resolve.CompileVariant(stage, new string[0], UnityEditor.Rendering.ShaderCompilerPlatform.D3D, BuildTarget.StandaloneWindows64);
            if (!compiled.Success)
                throw new Exception($"Resolve shader {stage} stage did not compile: " + string.Join("; ", Array.ConvertAll(compiled.Messages, m => m.message)));
        }

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        const string location = "Assets/Render.unity";
        if (!EditorSceneManager.SaveScene(scene, location)) throw new Exception("Failed to save temporary scene.");
        PlayerSettings.companyName = "NpcAutonomyKit";
        PlayerSettings.productName = "NpcRenderCheck";
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.runInBackground = true;
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { location },
            locationPathName = "../Build/NpcRenderCheck.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        });
        Debug.Log("RENDER_BUILD " + report.summary.result);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("Render player build failed");
    }
}
