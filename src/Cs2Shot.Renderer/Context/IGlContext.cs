namespace Cs2Shot.Renderer.Context;

/// <summary>
/// Abstraction for a headless OpenGL context.
/// v1 implements WglHeadlessContext (Windows). Linux EglHeadlessContext drops in post-v1.
/// </summary>
public interface IGlContext : IDisposable
{
    string RendererName { get; }
    string GlVersion { get; }
    void MakeCurrent();
}

public static class GlContextFactory
{
    public static IGlContext CreateHeadless()
    {
        if (OperatingSystem.IsWindows())
        {
            return new WglHeadlessContext();
        }

        throw new PlatformNotSupportedException(
            "Headless GL context is currently implemented for Windows (WGL) in v1. Linux EGL support is planned for post-v1.");
    }
}
