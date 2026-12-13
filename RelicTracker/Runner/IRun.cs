namespace RelicTracker.Runner;

// A job Reliquary does itself, driven by Update until it is finished.
public interface IRun
{
    bool Finished { get; }
    void Start();
    void Update();
    void Abort();
}
