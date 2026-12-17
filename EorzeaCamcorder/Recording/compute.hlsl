// cs_5_0

Texture2D<float4> viewportTexture : register(t0);
Texture2D<float4> maskTexture : register(t1);
Texture2D<float4> depthTexture : register(t2);
Texture2D<float4> worldNormalTexture : register(t3);

RWTexture2DArray<float4> OutputArray : register(u0);


[numthreads(8, 8, 1)]
void main(uint3 DTid : SV_DispatchThreadID)
{
    uint2 uv = DTid.xy;
    uint2 viewportSize;
    uint garbage;
    viewportTexture.GetDimensions(0, viewportSize.x, viewportSize.y, garbage);
    
    if (uv.x >= viewportSize.x || uv.y >= viewportSize.y)
        return;
    
    OutputArray[uint3(uv, 0)] = viewportTexture.Load(int3(uv, 0));
    
    float depth = depthTexture.Load(int3(uv, 0)).r;
    float mask = maskTexture.Load(int3(uv, 0)).a;
    OutputArray[uint3(uv, 1)] = float4(depth, mask, 0.0f, 1.0f);
    
    
    float3 normal = worldNormalTexture.Load(int3(uv, 0)).rgb;
    OutputArray[uint3(uv, 2)] = float4(normal, 1.0f);
    return;    
}
