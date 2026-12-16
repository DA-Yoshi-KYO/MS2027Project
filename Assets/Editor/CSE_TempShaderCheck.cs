using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;
using UnityEngine.Rendering;

// Temporary: compiles SHG_NTE_Skin's forward pass to see that it has no errors. Delete after use.
public static class CSE_TempShaderCheck
{
    [MenuItem("Tools/Temp Shader Check")]
    private static void Check()
    {
        var log = new StringBuilder();
        Shader shader = Shader.Find("Shader Graphs/SHG_NTE_Skin");
        log.AppendLine("shader " + (shader != null) + " hasError " + (shader != null && ShaderUtil.ShaderHasError(shader)));
        if (shader != null)
        {
            foreach (ShaderMessage m in ShaderUtil.GetShaderMessages(shader))
                log.AppendLine("import " + m.severity + " " + m.message + " " + m.file + ":" + m.line);
            ShaderData data = ShaderUtil.GetShaderData(shader);
            for (int s = 0; s < data.SubshaderCount; s++)
            {
                ShaderData.Subshader sub = data.GetSubshader(s);
                for (int p = 0; p < sub.PassCount; p++)
                {
                    ShaderData.Pass pass = sub.GetPass(p);
                    if (pass.Name != "ForwardOnly" && pass.Name != "ShadowCaster") continue;
                    foreach (string[] keywords in new[] { new string[0], new[] { "_ENABLE_SHADOW_MATTE" } })
                    foreach (ShaderType stage in new[] { ShaderType.Vertex, ShaderType.Fragment })
                    {
                        ShaderData.VariantCompileInfo info = pass.CompileVariant(stage, keywords, ShaderCompilerPlatform.D3D,
                            BuildTarget.StandaloneWindows64);
                        log.AppendLine("sub " + s + " pass " + pass.Name + " " + stage + " [" + string.Join(",", keywords) + "] success "
                                       + info.Success + " messages " + info.Messages.Length);
                        foreach (ShaderMessage m in info.Messages)
                            log.AppendLine("   " + m.severity + " " + m.message + " " + m.file + ":" + m.line);
                    }
                }
            }
        }
        File.WriteAllText("C:/Users/mrrhr/AppData/Local/Temp/claude/s/397991664151/scratchpad/shadercheck.txt", log.ToString());
        Debug.Log("[TempShaderCheck] done");
    }
}
