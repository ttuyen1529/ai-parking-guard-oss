namespace Apg.Connectors.Tests;

internal static class Fixture
{
    public static byte[] Bytes(string relative) =>
        File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", relative));
}
