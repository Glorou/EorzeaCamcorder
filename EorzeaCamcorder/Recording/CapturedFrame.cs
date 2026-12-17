using TerraFX.Interop.DirectX;
using TerraFX.Interop.Windows;

namespace EorzeaCamcorder.Recording;

public struct CapturedFrame
{
    public ComPtr<ID3D11Texture2D>[] Data;
    public int RepeatCount;
    public int Width;
    public int Height;
}
