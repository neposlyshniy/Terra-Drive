TEXTURE2D(_Clay);
SAMPLER(sampler_Clay);
TEXTURE2D(_ClayBump);
TEXTURE2D(_ClayMask);
TEXTURE2D(_SoilNoise);

half3 SoilNoise(float2 p)
{
    return SAMPLE_TEXTURE2D(_SoilNoise,sampler_Clay,p * .043).rgb;
}

half4 Trail(float2 p, half4 packed, half edge, half3 noise, inout half3 albedo, inout half3 n)
{
    half wear = saturate(packed.z) * edge;
    half grain = noise.b - .5;
    half variation = saturate(noise.x * .57 + noise.g * .43);
    albedo *= 1 + edge * ((variation - .5) * .53 + .15 * grain);
    half low = saturate(packed.w + .30 * packed.z);
    half wet = saturate(max(packed.x, packed.y) + low * packed.x * .27);
    half4 result = half4(0,0,wear,0);
    UNITY_BRANCH
    if (edge > 0 && (wet > 0 || low > .30))
    {
        float2 uv = p * .61 + (noise.rg - .5) * .12;
        half3 clay = SAMPLE_TEXTURE2D(_Clay,sampler_Clay,uv).rgb;
        half4 mask = SAMPLE_TEXTURE2D(_ClayMask,sampler_Clay,uv);
        half3 relief = UnpackNormalScale(SAMPLE_TEXTURE2D(_ClayBump,sampler_Clay,uv),.89);
        half island = (noise.y - .5) * .85 + grain * .46 + (mask.b - .5) * .34;
        half mud = smoothstep(.05,.81,packed.y + island * saturate(4 * packed.y)) * edge;
        half water = smoothstep(.43,.925,wet + island * .85 + .27 * low) * edge;
        half damp = saturate(wet * .72 + water * .25) * edge;
        half3 wetSoil = clay * half3(.88,.77,.65) * (.93 + .23 * variation);
        albedo = lerp(albedo,wetSoil,.88 * mud);
        albedo *= 1 - .25 * damp - .125 * wear;
        albedo *= lerp(1,mask.g,mud * .53);
        half3 mudN = lerp(n,relief,mud * .86);
        mudN.xy *= 1 - water * .68;
        n = normalize(mudN);
        result = half4(damp, water, wear, saturate(.35 + .61 * mask.a + .22 * grain + .07 * low));
    }
    else
    {
        albedo *= 1 - .125 * wear;
    }
    return result;
}

half Sheen(half original,half4 trail)
{
    half satin = lerp(original,.33,trail.x);
    return saturate(lerp(satin,max(.46,trail.w),trail.y) + .043 * trail.z);
}

