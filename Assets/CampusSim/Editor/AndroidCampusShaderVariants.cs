using UnityEditor;
using UnityEditor.Rendering;
using UnityEngine;

// The Android player needs these color passes for the campus meshes and terrain.
// URP stripped every ForwardLit variant in the mobile build even though its renderer is Forward.
public sealed class AndroidCampusShaderVariants : IShaderVariantStripper, IShaderVariantStripperSkipper
{
    public bool active => true;

    public bool SkipShader(Shader shader, ShaderSnippetData snippet)
    {
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android || snippet.passName != "ForwardLit")
            return true;

        return shader.name != "FlatKit/Stylized Surface" && shader.name != "FlatKit/Terrain" &&
            shader.name != "Universal Render Pipeline/Lit";
    }

    public bool CanRemoveVariant(Shader shader, ShaderSnippetData snippet, ShaderCompilerData variant) => false;
}
