using ScreenCastPresenter.Interop;

namespace ScreenCastPresenter.Core;

/// <summary>
/// "My camera" (rev 12, a user request: "the integrated camera at the same time I present"): the
/// presenter's camera small in a corner of what the audience sees, in one click with no picking.
/// It's the small picture (FR-68's inset) with the camera chosen for them: the one put there last,
/// else the PC's own camera (Windows says it's on the front panel, or it's called "Integrated…"),
/// else any real camera before a virtual one (OBS, a meeting app's), else none.
/// </summary>
internal static class MyCamera
{
    public static CameraDevice? Choose(IReadOnlyList<CameraDevice> cameras, string? lastId)
    {
        if (cameras.Count == 0) return null;
        return cameras.FirstOrDefault(c => lastId is { Length: > 0 } && c.Id == lastId)
            ?? cameras.FirstOrDefault(c => c.BuiltIn)
            ?? cameras.FirstOrDefault(c => LooksBuiltIn(c.Name))
            ?? cameras.FirstOrDefault(c => !LooksVirtual(c.Name))
            ?? cameras[0];
    }

    private static bool LooksBuiltIn(string name) =>
        name.Contains("integrated", StringComparison.OrdinalIgnoreCase) || name.Contains("built-in", StringComparison.OrdinalIgnoreCase)
        || name.Contains("internal", StringComparison.OrdinalIgnoreCase) || name.Contains("front", StringComparison.OrdinalIgnoreCase);

    private static bool LooksVirtual(string name) => name.Contains("virtual", StringComparison.OrdinalIgnoreCase);
}
