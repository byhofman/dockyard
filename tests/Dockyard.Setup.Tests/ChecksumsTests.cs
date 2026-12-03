using System.Security.Cryptography;
using System.Text;
using Dockyard.Core;

namespace Dockyard.Setup.Tests;

[Trait("Kind", "Unit")]
[Trait("Component", "Updates")]
public sealed class ChecksumsTests
{
    [Fact]
    public void Verifies_against_sha256sum_output()
    {
        var file = Path.Combine(Directory.CreateTempSubdirectory().FullName, "a.bin");
        File.WriteAllText(file, "content");
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("content")));

        Checksums.Verify($"0000  other\n{hash}  a.bin\n", file);
        Assert.Throws<InvalidOperationException>(() => Checksums.Verify($"{new string('0', 64)}  a.bin\n", file));
        Assert.Throws<InvalidOperationException>(() => Checksums.Verify($"{hash}  other\n", file));
    }
}
