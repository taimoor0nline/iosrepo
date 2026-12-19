namespace Robotics.Api;

public sealed record ArmRequest(double Link1, double Link2, double Shoulder, double Elbow)
{
    public bool IsValid() => Link1 > 0 && Link2 > 0 &&
        double.IsFinite(Link1) && double.IsFinite(Link2) &&
        double.IsFinite(Shoulder) && double.IsFinite(Elbow);
}

public sealed record Position(double X, double Y);

public sealed class EngineClient(HttpClient client)
{
    public Task<HttpResponseMessage> ForwardAsync(ArmRequest arm, CancellationToken ct) =>
        client.PostAsJsonAsync("/kinematics/forward", arm, ct);
}
