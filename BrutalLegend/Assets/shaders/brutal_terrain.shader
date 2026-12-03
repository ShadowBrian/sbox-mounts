// Brütal Legend 4-layer terrain blend shader with macro color map, baked occlusion, and per-layer normals (Borealis Slang standalone module).

#include "sbox/pass.slangh"

Mode( Forward );
Mode( Depth );
#include "sbox/common_features.slangh"

#include "sbox/shared.slangh"

struct VertexInput
{
	#include "sbox/common_vertex_input.slangh"
};

struct PixelInput
{
	#include "sbox/common_pixel_input.slangh"
};

#if ( PROGRAM == VFX_PROGRAM_VS )
#include "sbox/vertex.slangh"

[shader( "vertex" )] PixelInput MainVs( VertexInput v )
{
	PixelInput i = ProcessVertex( v );
	return FinalizeVertex( i );
}

#endif // VS

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

SamplerState g_sWrap  < Filter( Anisotropic ); AddressU( WRAP );  AddressV( WRAP ); >;
SamplerState g_sClamp < Filter( Bilinear );    AddressU( CLAMP ); AddressV( CLAMP ); >;

CreateInputTexture2D( Blend, Linear, 8, "None", "_blend", ",0/,0/0", Default4( 0.0, 0.0, 0.0, 1.0 ) );
Texture2D g_tBlend < Channel( RGBA, Box( Blend ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Occlusion, Linear, 8, "None", "_ao", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tOcclusion < Channel( RGBA, Box( Occlusion ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Macro, Srgb, 8, "None", "_macro", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tMacro < Channel( RGBA, Box( Macro ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Layer0, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tLayer0 < Channel( RGBA, Box( Layer0 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Layer1, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tLayer1 < Channel( RGBA, Box( Layer1 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Layer2, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tLayer2 < Channel( RGBA, Box( Layer2 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Layer3, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.0, 1.0, 1.0, 1.0 ) );
Texture2D g_tLayer3 < Channel( RGBA, Box( Layer3 ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

CreateInputTexture2D( Normal0, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal0 < Channel( RGBA, Box( Normal0 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Normal1, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal1 < Channel( RGBA, Box( Normal1 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Normal2, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal2 < Channel( RGBA, Box( Normal2 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

CreateInputTexture2D( Normal3, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1.0, 1.0 ) );
Texture2D g_tNormal3 < Channel( RGBA, Box( Normal3 ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

float4 g_vLayerTiling   < Default4( 12.0, 12.0, 12.0, 12.0 ); >;
float4 g_vRoughness     < Default4( 0.85, 0.85, 0.85, 0.85 ); >;
float4 g_vNormalScale   < Default4( 1.0, 1.0, 1.0, 1.0 ); >;
float4 g_vHasNormal     < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float4 g_vNormalDxt5    < Default4( 0.0, 0.0, 0.0, 0.0 ); >;
float3 g_vColor0        < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vColor1        < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vColor2        < Default3( 1.0, 1.0, 1.0 ); >;
float3 g_vColor3        < Default3( 1.0, 1.0, 1.0 ); >;
float g_flHasBlend      < Default1( 0.0 ); >;
float g_flHasOcclusion  < Default1( 0.0 ); >;
float g_flHasMacro      < Default1( 0.0 ); >;

float3 DecodeLayerNormal( Texture2D tex, float2 uv, float hasNorm, float isDxt5, float scale )
{
	if ( hasNorm < 0.5f )
		return float3( 0.0, 0.0, 1.0 );

	float4 s = Tex2DS( tex, g_sWrap, uv );
	float3 n;
	if ( isDxt5 > 0.5f )
	{
		n.x = s.a * 2.0 - 1.0;
		n.y = s.g * 2.0 - 1.0;
	}
	else
	{
		n.xy = s.xy * 2.0 - 1.0;
	}
	n.xy *= scale;
	n.z = sqrt( saturate( 1.0 - dot( n.xy, n.xy ) ) );
	return n;
}

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	Material m = Material::From( i );

	float2 tileUv = saturate( i.vTextureCoords.xy );

	float4 w = float4( 1.0, 0.0, 0.0, 0.0 );
	if ( g_flHasBlend > 0.5f )
	{
		float3 b = Tex2DS( g_tBlend, g_sClamp, tileUv ).rgb;
		float w1 = b.r;
		float w2 = b.g;
		float w3 = b.b;
		float w0 = saturate( 1.0 - ( w1 + w2 + w3 ) );
		float sum = max( w0 + w1 + w2 + w3, 0.0001 );
		w = float4( w0, w1, w2, w3 ) / sum;
	}

	float2 uv0 = tileUv * g_vLayerTiling.x;
	float2 uv1 = tileUv * g_vLayerTiling.y;
	float2 uv2 = tileUv * g_vLayerTiling.z;
	float2 uv3 = tileUv * g_vLayerTiling.w;

	float3 c0 = Tex2DS( g_tLayer0, g_sWrap, uv0 ).rgb * g_vColor0;
	float3 c1 = Tex2DS( g_tLayer1, g_sWrap, uv1 ).rgb * g_vColor1;
	float3 c2 = Tex2DS( g_tLayer2, g_sWrap, uv2 ).rgb * g_vColor2;
	float3 c3 = Tex2DS( g_tLayer3, g_sWrap, uv3 ).rgb * g_vColor3;

	float3 detailAlbedo = c0 * w.x + c1 * w.y + c2 * w.z + c3 * w.w;

	float3 n0 = DecodeLayerNormal( g_tNormal0, uv0, g_vHasNormal.x, g_vNormalDxt5.x, g_vNormalScale.x );
	float3 n1 = DecodeLayerNormal( g_tNormal1, uv1, g_vHasNormal.y, g_vNormalDxt5.y, g_vNormalScale.y );
	float3 n2 = DecodeLayerNormal( g_tNormal2, uv2, g_vHasNormal.z, g_vNormalDxt5.z, g_vNormalScale.z );
	float3 n3 = DecodeLayerNormal( g_tNormal3, uv3, g_vHasNormal.w, g_vNormalDxt5.w, g_vNormalScale.w );
	float3 nTS = normalize( n0 * w.x + n1 * w.y + n2 * w.z + n3 * w.w );

	float roughness = dot( g_vRoughness, w );

	float3 albedo = detailAlbedo;
	if ( g_flHasMacro > 0.5f )
	{
		float3 macro = Tex2DS( g_tMacro, g_sClamp, tileUv ).rgb;
		albedo = lerp( detailAlbedo, macro, 0.30 );
	}

	float ao = 1.0;
	if ( g_flHasOcclusion > 0.5f )
	{
		float4 occ = Tex2DS( g_tOcclusion, g_sClamp, tileUv );
		ao = saturate( occ.r );
		albedo *= lerp( 0.72, 1.0, ao );
	}

	m.Albedo = albedo;
	m.Normal = normalize( TransformNormal( nTS, i.vNormalWs, i.vTangentUWs, i.vTangentVWs ) );
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;
	m.TextureCoords = tileUv;
	m.Roughness = clamp( roughness, 0.80, 0.96 );
	m.Metalness = 0.0;
	m.Emission = 0.0;
	m.AmbientOcclusion = ao;
	m.TintMask = 1.0;
	m.Opacity = 1.0;
	m.Transmission = 0.0;

	return ShadingModelStandard::Shade( i, m );
}

#endif // PS
