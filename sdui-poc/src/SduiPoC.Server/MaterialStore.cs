using Sdui.Contracts;

namespace SduiPoC.Server;

public sealed class Material
{
    public string Id { get; set; } = string.Empty;
    public string Code { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string UomId { get; set; } = string.Empty;
    public string Status { get; set; } = string.Empty;
    public string RowVersion { get; set; } = string.Empty;
    public DateTime UpdatedAt { get; set; }
}

public sealed class Uom
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
}

public sealed class WriteError
{
    public static readonly WriteError None = new();
    public bool NotFound { get; init; }
    public bool Conflict { get; init; }
    public bool DuplicateCode { get; init; }
}

public sealed class QueryPage
{
    public List<Dictionary<string, string>> Items { get; init; } = new();
    public int TotalCount { get; init; }
}

/// <summary>
/// In-memory store with 40,000 seeded rows to exercise server-side paging.
/// Production would use SQL Server with a projection + indexed ORDER BY
/// (keyset for next/previous, offset only when random page jump is required).
/// </summary>
public sealed class MaterialStore
{
    public const int SeedCount = 40_000;

    private readonly object _sync = new();
    private readonly List<Material> _items = new(SeedCount);
    private readonly List<Uom> _uoms = new()
    {
        new Uom { Id = "U01", Name = "Cái" },
        new Uom { Id = "U02", Name = "Kg" },
        new Uom { Id = "U03", Name = "Lít" },
        new Uom { Id = "U04", Name = "Mét" },
        new Uom { Id = "U05", Name = "Hộp" }
    };
    private readonly Dictionary<string, string> _uomNames;

    public MaterialStore()
    {
        _uomNames = _uoms.ToDictionary(u => u.Id, u => u.Name, StringComparer.Ordinal);
        var origin = new DateTime(2025, 1, 1, 8, 0, 0, DateTimeKind.Utc);
        for (var i = 1; i <= SeedCount; i++)
        {
            var uom = _uoms[(i - 1) % _uoms.Count];
            _items.Add(new Material
            {
                Id = "M" + i.ToString("D6"),
                Code = "VT-" + i.ToString("D5"),
                Name = "Vật tư mẫu " + i.ToString("D5"),
                UomId = uom.Id,
                Status = i % 17 == 0 ? "Inactive" : "Active",
                RowVersion = Guid.NewGuid().ToString("N"),
                UpdatedAt = origin.AddMinutes(i * 7)
            });
        }
    }

    public IReadOnlyList<Uom> GetUoms() => _uoms.Select(u => new Uom { Id = u.Id, Name = u.Name }).ToList();

    public bool UomExists(string uomId) => uomId != null && _uomNames.ContainsKey(uomId);

    public bool CodeExists(string code, string excludeId)
    {
        lock (_sync)
        {
            return _items.Any(m =>
                !string.Equals(m.Id, excludeId, StringComparison.Ordinal) &&
                string.Equals(m.Code, code, StringComparison.OrdinalIgnoreCase));
        }
    }

    public Material? GetById(string id)
    {
        lock (_sync)
        {
            var found = _items.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
            return found == null ? null : Clone(found);
        }
    }

    public QueryPage Query(int page, int pageSize, string sortField, string sortDirection)
    {
        List<Material> snapshot;
        lock (_sync)
        {
            snapshot = _items.ToList();
        }

        var descending = string.Equals(sortDirection, "desc", StringComparison.OrdinalIgnoreCase);
        IEnumerable<Material> ordered = (sortField ?? "code") switch
        {
            "name" => descending
                ? snapshot.OrderByDescending(m => m.Name, StringComparer.OrdinalIgnoreCase).ThenByDescending(m => m.Code, StringComparer.OrdinalIgnoreCase)
                : snapshot.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ThenBy(m => m.Code, StringComparer.OrdinalIgnoreCase),
            "status" => descending
                ? snapshot.OrderByDescending(m => m.Status, StringComparer.Ordinal).ThenByDescending(m => m.Code, StringComparer.OrdinalIgnoreCase)
                : snapshot.OrderBy(m => m.Status, StringComparer.Ordinal).ThenBy(m => m.Code, StringComparer.OrdinalIgnoreCase),
            "updatedAt" => descending
                ? snapshot.OrderByDescending(m => m.UpdatedAt).ThenByDescending(m => m.Code, StringComparer.OrdinalIgnoreCase)
                : snapshot.OrderBy(m => m.UpdatedAt).ThenBy(m => m.Code, StringComparer.OrdinalIgnoreCase),
            _ => descending
                ? snapshot.OrderByDescending(m => m.Code, StringComparer.OrdinalIgnoreCase)
                : snapshot.OrderBy(m => m.Code, StringComparer.OrdinalIgnoreCase)
        };

        var items = ordered
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .Select(ToRow)
            .ToList();

        return new QueryPage { Items = items, TotalCount = snapshot.Count };
    }

    public Material? Create(string code, string name, string uomId, string status)
    {
        lock (_sync)
        {
            if (_items.Any(m => string.Equals(m.Code, code, StringComparison.OrdinalIgnoreCase)))
            {
                return null;
            }

            var material = new Material
            {
                Id = "M" + Guid.NewGuid().ToString("N"),
                Code = code.Trim(),
                Name = name.Trim(),
                UomId = uomId,
                Status = status,
                RowVersion = Guid.NewGuid().ToString("N"),
                UpdatedAt = DateTime.UtcNow
            };
            _items.Add(material);
            return Clone(material);
        }
    }

    public Material? Update(string id, string expectedRowVersion, string name, string uomId, string status, out WriteError error)
    {
        lock (_sync)
        {
            var material = _items.FirstOrDefault(m => string.Equals(m.Id, id, StringComparison.Ordinal));
            if (material == null)
            {
                error = new WriteError { NotFound = true };
                return null;
            }
            if (!string.Equals(material.RowVersion, expectedRowVersion, StringComparison.Ordinal))
            {
                error = new WriteError { Conflict = true };
                return null;
            }

            material.Name = name.Trim();
            material.UomId = uomId;
            material.Status = status;
            material.RowVersion = Guid.NewGuid().ToString("N");
            material.UpdatedAt = DateTime.UtcNow;
            error = WriteError.None;
            return Clone(material);
        }
    }

    public bool Delete(string id, string expectedRowVersion, out WriteError error)
    {
        lock (_sync)
        {
            var index = _items.FindIndex(m => string.Equals(m.Id, id, StringComparison.Ordinal));
            if (index < 0)
            {
                error = new WriteError { NotFound = true };
                return false;
            }
            if (!string.Equals(_items[index].RowVersion, expectedRowVersion, StringComparison.Ordinal))
            {
                error = new WriteError { Conflict = true };
                return false;
            }
            _items.RemoveAt(index);
            error = WriteError.None;
            return true;
        }
    }

    public Dictionary<string, string> ToRow(Material m) => new()
    {
        ["id"] = m.Id,
        ["code"] = m.Code,
        ["name"] = m.Name,
        ["uomId"] = m.UomId,
        ["uomName"] = _uomNames.TryGetValue(m.UomId, out var uomName) ? uomName : m.UomId,
        ["status"] = m.Status,
        ["updatedAt"] = m.UpdatedAt.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ"),
        ["rowVersion"] = m.RowVersion
    };

    private static Material Clone(Material m) => new()
    {
        Id = m.Id,
        Code = m.Code,
        Name = m.Name,
        UomId = m.UomId,
        Status = m.Status,
        RowVersion = m.RowVersion,
        UpdatedAt = m.UpdatedAt
    };
}
