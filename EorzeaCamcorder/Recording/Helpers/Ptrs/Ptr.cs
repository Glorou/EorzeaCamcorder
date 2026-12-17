using System;
using System.Runtime.InteropServices;

namespace EorzeaCamcorder.Recording.Helpers.Ptrs;

public static unsafe partial class Ptr
{
    public static Ptr<T> For<T>(nint ptr) where T : unmanaged => (Ptr<T>) ptr;
    public static Ptr<T> For<T>(T* ptr) where T : unmanaged => (Ptr<T>) ptr;
}

/// <summary>
/// Based on ClientStructs Pointer to work around generics limitations,
/// but using a field instead of a property to allow for &ptr->Value for T**
/// and some other tweaks.
/// Assumes 64-bit pointers.
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public readonly unsafe partial struct Ptr<T> : IEquatable<Ptr<T>>, IComparable<Ptr<T>> where T : unmanaged
{
    public readonly T* Value;

    private Ptr(T* p)
    {
        Value = p;
    }

    public static implicit operator T*(Ptr<T> p) => p.Value;
    public static implicit operator Ptr<T>(T* p) => new(p);

    public static explicit operator nint(Ptr<T> p) => (nint) p.Value;
    public static explicit operator Ptr<T>(nint p) => new((T*) p);


    

    public override string ToString() => $"Ptr<{typeof(T).FullName}>(0x{(long) (nint) Value:X16})";

    public bool Equals(Ptr<T> other) => Value == other.Value;
    public override bool Equals(object? obj) => obj is Ptr<T> other && Equals(other);
    public override int GetHashCode() => ((nint) Value).GetHashCode();
    public static bool operator ==(Ptr<T> left, Ptr<T> right) => left.Value == right.Value;
    public static bool operator !=(Ptr<T> left, Ptr<T> right) => left.Value != right.Value;

    public int CompareTo(Ptr<T> other) => ((nint) Value).CompareTo((nint) other.Value);
    public static bool operator <(Ptr<T> left, Ptr<T> right) => left.Value < right.Value;
    public static bool operator >(Ptr<T> left, Ptr<T> right) => left.Value > right.Value;
    public static bool operator <=(Ptr<T> left, Ptr<T> right) => left.Value <= right.Value;
    public static bool operator >=(Ptr<T> left, Ptr<T> right) => left.Value >= right.Value;
}
