namespace SduiPoC.Server;

/// <summary>
/// Server sở hữu các action handler đã triển khai và operation API tương ứng.
/// UI Definition chỉ được tham chiếu đúng các ID này; publish gate chặn mọi
/// drift giữa schema, contract API và code server.
/// </summary>
public static class ServerActionMap
{
    public static readonly IReadOnlyDictionary<string, string> ExpectedOperationByAction =
        new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["material.create"] = "material.create",
            ["material.edit"] = "material.get",
            ["material.delete"] = "material.delete",
            ["material.submitCreate"] = "material.create",
            ["material.submitUpdate"] = "material.update"
        };
}
