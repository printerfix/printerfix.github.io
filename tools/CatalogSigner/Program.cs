using System.Text;
using PrinterTool.Core.Adapters;
using PrinterTool.Core.Drivers;

if (args.Length == 0)
{
    Console.WriteLine("Usage:");
    Console.WriteLine("  CatalogSigner keygen <private-key-file>");
    Console.WriteLine("  CatalogSigner sign <catalog-dir> <private-key-file>");
    Console.WriteLine("  CatalogSigner verify <catalog-dir>");
    Console.WriteLine("  CatalogSigner inspect-inf <inf-path> [package-root]");
    Console.WriteLine("  CatalogSigner inventory");
    return 1;
}

switch (args[0].ToLowerInvariant())
{
    case "keygen":
    {
        if (args.Length < 2) { Console.Error.WriteLine("Missing private key output path."); return 1; }
        var (priv, pub) = CatalogSignature.GenerateKeyPairForMaintainer();
        File.WriteAllText(args[1], priv, new UTF8Encoding(false));
        Console.WriteLine("PublicKeySpkiBase64=" + pub);
        Console.WriteLine("Private key written to " + args[1] + ". Keep it offline and never commit it.");
        return 0;
    }
    case "sign":
    {
        if (args.Length < 3) { Console.Error.WriteLine("Usage: CatalogSigner sign <catalog-dir> <private-key-file>"); return 1; }
        var catalogFile = Path.Combine(args[1], "drivers.json");
        var sigFile = Path.Combine(args[1], "drivers.json.sig");
        var bytes = File.ReadAllBytes(catalogFile);
        var priv = File.ReadAllText(args[2]).Trim();
        var sig = CatalogSignature.SignForMaintainer(bytes, priv);
        File.WriteAllText(sigFile, Convert.ToBase64String(sig), new UTF8Encoding(false));
        Console.WriteLine("Signed " + catalogFile + " -> " + sigFile);
        return 0;
    }
    case "verify":
    {
        if (args.Length < 2) { Console.Error.WriteLine("Usage: CatalogSigner verify <catalog-dir>"); return 1; }
        var bytes = File.ReadAllBytes(Path.Combine(args[1], "drivers.json"));
        var sig = Convert.FromBase64String(File.ReadAllText(Path.Combine(args[1], "drivers.json.sig")).Trim());
        var ok = CatalogSignature.Verify(bytes, sig);
        Console.WriteLine(ok ? "Signature valid." : "Signature INVALID.");
        return ok ? 0 : 2;
    }
    case "inspect-inf":
    {
        if (args.Length < 2) { Console.Error.WriteLine("Missing INF path."); return 1; }
        var inf = InfParser.Parse(args[1]);
        Console.WriteLine($"File: {inf.InfName}");
        Console.WriteLine($"Class: {inf.ClassName}");
        Console.WriteLine($"Provider: {inf.Provider}");
        Console.WriteLine($"DriverVer: {inf.DriverVersion} ({inf.DriverDateRaw})");
        Console.WriteLine($"Models ({inf.Models.Count}):");
        foreach (var m in inf.Models.Take(12)) Console.WriteLine("  " + m);
        if (args.Length >= 3)
        {
            var root = args[2];
            var missing = InfParser.FindMissingRequiredFiles(inf, root);
            Console.WriteLine($"Missing required files ({missing.Count}): " + string.Join(", ", missing.Take(12)));
        }
        return 0;
    }
    case "inventory":
    {
        var adapter = new PrintManagementAdapter(new PowerShellHost());
        var inv = await adapter.GetInventoryAsync();
        Console.WriteLine("Queues read: " + inv.Queues.Count);
        foreach (var q in inv.Queues)
        {
            Console.WriteLine($"- {q.Name} | port={q.PortName} ({q.Port.Protocol}, ip={q.Port.IpAddress ?? "-"}, wsd={q.Port.Wsd}) | driver={q.DriverName} v{q.Driver.Version} inf={q.Driver.InfPath} | jobs={q.Jobs.Count} | config={q.Config.Summary} | shared={q.Shared}/{q.ShareName}");
        }
        return 0;
    }
    default:
        Console.Error.WriteLine("Unknown command.");
        return 1;
}
