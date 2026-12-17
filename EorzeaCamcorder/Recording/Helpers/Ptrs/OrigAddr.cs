using System.IO;
using System.Text;

namespace EorzeaCamcorder.Recording.Helpers.Ptrs;

/// <summary>
/// Represents an address mapped to an original PE module file location.
/// </summary>
public readonly unsafe partial record struct OrigAddr<T>(nint Value, string? FileName, long? Position, nint? Copy) where T : unmanaged
{
    public OrigAddr(T* value, string? fileName, long? position, nint? copy)
        : this((nint) value, fileName, position, copy)
    {
    }

    public bool IsValid => Value != default && (Copy.HasValue || (!string.IsNullOrEmpty(FileName) && Position.HasValue));

    public override string ToString()
    {
        var sb = new StringBuilder();

        sb.Append("OrigAddr(0x");
        sb.Append(((long) Value).ToString("X16"));

        if (Copy is { } copy)
        {
            sb.Append("=copy>0x");
            sb.Append(((long) copy).ToString("X16"));
        }

        {
            if (FileName is { Length: > 0 } fileName && Position is { } position)
            {
                sb.Append("=orig>");
                sb.Append(Path.GetFileName(fileName));
                sb.Append('+');
                sb.Append(position.ToString("X"));
            }
        }

        return sb.Append(')').ToString();
    }
}
