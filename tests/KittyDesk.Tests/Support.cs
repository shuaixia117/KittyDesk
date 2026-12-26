namespace KittyDesk.Tests;

public abstract class TempDir : IDisposable
{
    protected readonly string Dir = Directory.CreateTempSubdirectory("kitty").FullName;
    protected static string Defaults => Path.Combine(AppContext.BaseDirectory, "config");
    protected DataStore Store(bool starter = true) => new(Dir, starter ? Defaults : null);
    protected static DateTime At(string s) => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture);
    public void Dispose() => Directory.Delete(Dir, true);
}
