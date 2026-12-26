namespace Patchbay;

public static class AssetIcons
{
    public static string Of(AssetKind kind) => kind switch
    {
        AssetKind.Laptop => "laptop", AssetKind.Desktop => "pc-case", AssetKind.Monitor => "monitor", AssetKind.Phone => "smartphone",
        AssetKind.Printer => "printer", AssetKind.Network => "router", AssetKind.Server => "server", _ => "headphones"
    };
}
