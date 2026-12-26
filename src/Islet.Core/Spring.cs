namespace Islet.Core;

/// <summary>
/// A damped spring described the way Apple's animation APIs do: <c>response</c> is roughly how long
/// it takes to arrive (seconds) and <c>damping</c> is how much it overshoots (1 = not at all).
/// Uses the closed-form solution, so it is exact at any frame rate and can never blow up.
/// </summary>
public sealed class Spring
{
    private double _response = 0.4;
    private double _damping = 1;

    public Spring(double value = 0, double epsilon = 0.01)
    {
        Value = Target = value;
        Epsilon = epsilon;
    }

    public double Value { get; private set; }
    public double Velocity { get; private set; }
    public double Target { get; set; }
    public double Epsilon { get; }

    public double Response { get => _response; set => _response = Math.Max(0.01, value); }
    public double Damping { get => _damping; set => _damping = Math.Clamp(value, 0.1, 1); }

    public bool IsSettled => Value == Target && Velocity == 0;

    public void Tune(double response, double damping)
    {
        Response = response;
        Damping = damping;
    }

    public void Snap(double value)
    {
        Value = Target = value;
        Velocity = 0;
    }

    public void Nudge(double velocity) => Velocity += velocity;

    public void Step(double dt)
    {
        if (IsSettled || !(dt > 0)) return;

        double x = Value - Target, v = Velocity;
        double w = 2 * Math.PI / _response, z = _damping;
        double e = Math.Exp(-z * w * dt);

        if (z < 1)
        {
            double wd = w * Math.Sqrt(1 - z * z);
            double c = Math.Cos(wd * dt), s = Math.Sin(wd * dt);
            Value = Target + e * (x * c + (v + z * w * x) / wd * s);
            Velocity = e * (v * c - (z * w * v + w * w * x) / wd * s);
        }
        else
        {
            double k = v + w * x;
            Value = Target + e * (x + k * dt);
            Velocity = e * (v - w * k * dt);
        }

        if (Math.Abs(Value - Target) < Epsilon && Math.Abs(Velocity) < Epsilon * 10)
        {
            Value = Target;
            Velocity = 0;
        }
    }
}
