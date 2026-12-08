using LaptopMirroring.Core.Rendering;
using Xunit;

namespace LaptopMirroring.Tests;

public class ShaderTests
{
    private static string ShaderDir([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "LaptopMirroring.Core", "Rendering", "Shaders"));

    /// <summary>
    /// 嵌入的預編譯著色器必須跟 HLSL 原始碼一致。改了 HLSL 時，設環境變數 UPDATE_SHADERS=1 跑一次測試會重新產生 .cso，
    /// 再建置一次即可。
    /// </summary>
    [Theory]
    [InlineData("VSMain", "vs_5_0")]
    [InlineData("PSMain", "ps_5_0")]
    public void Embedded_bytecode_matches_hlsl(string entry, string profile)
    {
        byte[] compiled = ShaderBytecode.Compile(entry, profile);
        string path = Path.Combine(ShaderDir(), entry + ".cso");
        if (Environment.GetEnvironmentVariable("UPDATE_SHADERS") == "1")
        {
            Directory.CreateDirectory(ShaderDir());
            File.WriteAllBytes(path, compiled);
        }
        Assert.True(File.Exists(path), $"缺少 {path}，請用 UPDATE_SHADERS=1 產生");
        Assert.Equal(compiled, File.ReadAllBytes(path));
        Assert.Equal(compiled, ShaderBytecode.Load(entry, profile));
    }
}
