using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures.TextureWraps;

namespace EorzeaCamcorder.Recording;

public class DalamudTextureWrapWrapper : IDalamudTextureWrap
{
    public void Dispose()
    {
        
    }

    public ImTextureID Handle { get; set; }
    public int Width { get; set; }
    public int Height { get; set; }
}
