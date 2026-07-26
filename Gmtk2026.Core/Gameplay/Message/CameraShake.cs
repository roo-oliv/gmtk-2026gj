namespace Gmtk2026.Gameplay.Message;

/// <summary>"Jolt the view." Answered by <c>CameraShakeSystem</c>. Strength is in WORLD pixels (the camera
/// magnifies it by the zoom like everything else), so 2 is already visible.</summary>
public readonly record struct CameraShake(float Strength, float Seconds);
