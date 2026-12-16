using System.Text.Json;

namespace SduiPoC.Server;

/// <summary>
/// Kiểm tra cấu trúc JSON thô trước/sau khi deserialize DTO: System.Text.Json
/// không từ chối key trùng trong cùng object (last-wins), nên phải chặn ở raw
/// để mọi parser đều thấy cùng một nghĩa. Property lạ được chặn bởi
/// JsonUnmappedMemberHandling.Disallow trong UiDefinitionRegistry.Deserialize.
/// </summary>
public static class RawDefinitionGate
{
    public static List<ValidationIssue> FindDuplicateKeys(byte[] rawJson)
    {
        var issues = new List<ValidationIssue>();
        using var doc = JsonDocument.Parse(rawJson);
        CheckElement(doc.RootElement, "$", issues);
        return issues;
    }

    private static void CheckElement(JsonElement element, string path, List<ValidationIssue> issues)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var property in element.EnumerateObject())
            {
                string childPath = path + "." + property.Name;
                if (!seen.Add(property.Name))
                {
                    issues.Add(new ValidationIssue
                    {
                        Code = "DUPLICATE_KEY",
                        Path = childPath,
                        Message = "Property '" + property.Name + "' bị trùng trong cùng một object (không phân biệt hoa thường)."
                    });
                }
                CheckElement(property.Value, childPath, issues);
            }
        }
        else if (element.ValueKind == JsonValueKind.Array)
        {
            int index = 0;
            foreach (var item in element.EnumerateArray())
            {
                CheckElement(item, path + "[" + index + "]", issues);
                index++;
            }
        }
    }
}
