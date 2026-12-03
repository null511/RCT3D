namespace RCT3D.Camera;

internal sealed class FirstPersonSpeed
{
    private const float MinimumSpeed = 0.0f;
    private const float MaximumSpeed = 100.0f;
    private const float ScrollSpeedFactor = 1.1f;
    private const float ZeroSpeedRecovery = 0.1f;

    public float Value { get; private set; } = 40.0f;


    public void HandleScroll(float scrollDelta)
    {
        if (Value == MinimumSpeed && scrollDelta > 0.0f) Value = ZeroSpeedRecovery;

        Value = Math.Clamp(Value * MathF.Pow(ScrollSpeedFactor, scrollDelta), MinimumSpeed, MaximumSpeed);
    }
}
