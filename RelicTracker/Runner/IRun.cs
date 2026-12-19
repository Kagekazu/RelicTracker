namespace RelicTracker.Runner;

public interface IRun
{
    bool Finished { get; }
    void Start();
    void Update();
    void Abort();
}
