using System;

namespace EorzeaCamcorder.Recording.Helpers.Ptrs;

public static unsafe class PtrExtensions
{


    /// <summary>
    /// Verifies that the given address is not null.
    /// </summary>
    /// <param name="addr"></param>
    /// <returns></returns>
    /// <exception cref="NullReferenceException"></exception>
    public static nint NotNull(this nint addr)
    {
        if (addr == 0)
        {
            throw new NullReferenceException();
        }

        return addr;
    }


}
