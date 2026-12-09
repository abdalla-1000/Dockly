sampler2D input    : register(s0);
sampler2D waterMap : register(s1);
sampler2D shapeMap : register(s2);

float  Time     : register(c0);
float4 FlowInfo : register(c1); // x=bulgeUvY, y=bulgeStrength, z=unused, w=tileY
float4 TintInfo : register(c2); // x=isLight, y=midUvX, z=tileX, w=dispersionAmp

float4 main(float2 uv : TEXCOORD0) : COLOR
{
    // 1. Broad organic liquid wave flowing strictly top-to-bottom
    float2 flowUv = frac(float2(uv.x * TintInfo.z, uv.y * FlowInfo.w - Time * 0.13));
    float4 flow = tex2D(waterMap, flowUv);

    float side = saturate((uv.x - TintInfo.y) * 6.0 + 0.5);
    float edgeWave = lerp(flow.r, flow.g, side) * 2.0 - 1.0;

    // Smooth circular hover bubble swell + asymmetric wavy liquid contour
    float dHover = (uv.y - FlowInfo.x) * 3.8;
    float hProf = saturate(1.0 - dHover * dHover);
    float hSwell = hProf * hProf * FlowInfo.y;
    float swell = 1.0 - (hSwell + edgeWave * 0.14);

    float2 shapeUv = float2(TintInfo.y + (uv.x - TintInfo.y) * swell, uv.y);
    float4 shape = tex2D(shapeMap, shapeUv);
    float cov = shape.a;
    float2 capN = shape.rg * 2.0 - 1.0;
    float rim = shape.b;

    // 2. Smooth interior water-lens refraction + subtle meniscus RGB dispersion
    float2 waveN = float2(flow.b * 2.0 - 1.0, (flow.r - flow.g) * 1.2);
    float2 totalN = capN + waveN * 0.24;

    float2 refr = totalN * float2(0.080, 0.025);
    float2 disp = capN * (rim * TintInfo.w);

    float3 bg;
    bg.r = tex2D(input, saturate(uv - refr - disp)).r;
    bg.g = tex2D(input, saturate(uv - refr)).g;
    bg.b = tex2D(input, saturate(uv - refr + disp)).b;

    // 3. Pure crystal-water depth tint + deep wet meniscus dark border (zero white stripes)
    float3 waterTint = lerp(float3(0.06, 0.20, 0.36), float3(0.70, 0.88, 1.00), TintInfo.x);
    float3 col = lerp(bg, waterTint, 0.08 + rim * 0.18);

    col *= 1.0 - rim * (0.28 + saturate(capN.x * 0.40 + capN.y * 0.30) * 0.18);

    // Glossy specular + crisp white top-left curved rim + soft aqua bottom-right caustic glint
    float spec = saturate(dot(totalN, float2(-0.44, -0.56)) + 0.44);
    spec = spec * spec;
    spec = spec * spec;

    float topRim = saturate(-capN.x * 0.55 - capN.y * 0.70) * rim;
    float botRim = saturate(capN.x * 0.45 + capN.y * 0.55) * rim;
    col += float3(0.96, 0.99, 1.00) * (topRim * 0.72 + spec * 0.42)
         + float3(0.76, 0.92, 1.00) * (botRim * 0.34);

    // Subtle circular liquid bubble halo on hovered icon
    col += float3(0.86, 0.96, 1.00) * (hSwell * 0.50 * (0.35 + rim));

    return float4(col * cov, cov);
}
