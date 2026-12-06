// HEADER: Description = "Baldur's Gate 3 double-sided alpha-cutout shader (fur, feathers, hair, foliage)";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

#define S_UV2 1
#define CUSTOM_MATERIAL_INPUTS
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
	return FinalizeVertex( ProcessVertex( v ) );
}
#endif

#if ( PROGRAM == VFX_PROGRAM_PS )
#include "sbox/pixel.slangh"

BoolAttribute( alphatest, true );
RenderState( CullMode, NONE );

CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 0.72, 0.72, 0.72, 1 ) );
CreateInputTexture2D( Normal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
CreateInputTexture2D( Physical, Linear, 8, "None", "_physical", ",0/,0/0", Default4( 0, 0.72, 1, 1 ) );
CreateInputTexture2D( Emissive, Srgb, 8, "None", "_emissive", ",0/,0/0", Default4( 0, 0, 0, 1 ) );
CreateInputTexture2D( Mask, Linear, 8, "None", "_mask", ",0/,0/0", Default4( 1, 1, 1, 1 ) );
CreateInputTexture2D( DyeMask, Linear, 8, "None", "_dye", ",0/,0/0", Default4( 0, 0, 0, 0 ) );
CreateInputTexture2D( BodyColor, Srgb, 8, "None", "_bodycolor", ",0/,0/0", Default4( 1, 1, 1, 1 ) );

Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tPhysical < Channel( RGBA, Box( Physical ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tEmissive < Channel( RGBA, Box( Emissive ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;
Texture2D g_tMask < Channel( RGBA, Box( Mask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tDyeMask < Channel( RGBA, Box( DyeMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tBodyColor < Channel( RGBA, Box( BodyColor ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

float3 g_vTint < Default3( 1, 1, 1 ); >;
float3 g_vDyeR < Default3( 1, 1, 1 ); >;
float3 g_vDyeG < Default3( 1, 1, 1 ); >;
float3 g_vDyeB < Default3( 1, 1, 1 ); >;
float g_flRoughness < Default( 0.72 ); >;
float g_flMetalness < Default( 0 ); >;
float g_flNormalScale < Default( 1 ); >;
float g_flGlowStrength < Default( 0 ); >;
bool g_bHasColor < Default( 0 ); >;
bool g_bHasTint < Default( 0 ); >;
bool g_bHasNormal < Default( 0 ); >;
bool g_bNormalInAlpha < Default( 0 ); >;
bool g_bHasPhysical < Default( 0 ); >;
bool g_bHasEmissive < Default( 0 ); >;
bool g_bHasAlphaMask < Default( 0 ); >;
bool g_bHasDyeMask < Default( 0 ); >;
bool g_bColorUsesUv1 < Default( 0 ); >;
bool g_bHasBodyColor < Default( 0 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i, bool bIsFrontFace : SV_IsFrontFace ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;
	float2 colorUv = g_bColorUsesUv1 ? i.vTextureCoords.zw : uv;

	float3 tint = g_bHasTint ? g_vTint : float3( 1, 1, 1 );
	float4 color = g_bHasColor ? g_tColor.Sample( g_sAniso, colorUv ) : float4( 0.45, 0.45, 0.45, 1 );
	if ( g_bHasBodyColor )
		color.rgb *= g_tBodyColor.Sample( g_sAniso, i.vTextureCoords.zw ).rgb;

	if ( g_bHasDyeMask )
	{
		// BG3 MSKColor / MSKcloth dyeing in linear space: R=Primary/Color01, G=Secondary/Color02, B=Tertiary/Color03.
		float4 dyeMask = g_tDyeMask.Sample( g_sAniso, colorUv );
		float maskSum = dyeMask.r + dyeMask.g + dyeMask.b;
		if ( maskSum > 0.01 )
		{
			float3 dyeColor = ( dyeMask.r * g_vDyeR + dyeMask.g * g_vDyeG + dyeMask.b * g_vDyeB ) / max( 1.0, maskSum );
			color.rgb *= lerp( float3( 1, 1, 1 ), dyeColor, saturate( maskSum ) );
		}
		color.rgb *= tint;
	}
	else
	{
		color.rgb *= tint;
	}

	float alpha = g_bHasAlphaMask ? g_tMask.Sample( g_sAniso, uv ).a : color.a;
	if ( alpha < 0.4 )
		discard;

	float faceSign = bIsFrontFace ? 1.0 : -1.0;
	float3 baseNormalWs = normalize( i.vNormalWs ) * faceSign;
	float3 worldNormal = baseNormalWs;
	if ( g_bHasNormal )
	{
		// BG3 stores DXT5nm normals: X in alpha, Y in green; Z is reconstructed.
		float4 normalSample = g_tNormal.Sample( g_sAniso, uv );
		float3 tangentNormal;

		if ( g_bNormalInAlpha )
		{
			tangentNormal = float3( normalSample.a, normalSample.g, 0 ) * 2 - 1;
			tangentNormal.z = sqrt( saturate( 1 - dot( tangentNormal.xy, tangentNormal.xy ) ) );
		}
		else
		{
			tangentNormal = normalSample.rgb * 2 - 1;
		}

		float normalScale = g_flNormalScale > 0 ? g_flNormalScale : 1.0;
		tangentNormal.xy *= normalScale;
		tangentNormal = normalize( tangentNormal );
		worldNormal = Vec3TsToWsNormalized( tangentNormal, baseNormalWs, i.vTangentUWs, i.vTangentVWs );
	}

	// Physical map: R metallic, G roughness, B ambient occlusion.
	float4 physical = g_tPhysical.Sample( g_sAniso, uv );
	float defaultRoughness = g_flRoughness > 0 ? g_flRoughness : 0.72;
	float metalness = g_bHasPhysical ? physical.r : g_flMetalness;
	float roughness = g_bHasPhysical ? physical.g : defaultRoughness;
	float occlusion = g_bHasPhysical ? physical.b : 1;

	float3 emission = g_bHasEmissive ? g_tEmissive.Sample( g_sAniso, uv ).rgb * g_flGlowStrength : float3( 0, 0, 0 );

	Material m = Material::Init();
	m.Albedo = color.rgb;
	m.Opacity = 1.0;
	m.Normal = worldNormal;
	m.Roughness = max( 0.04, roughness );
	m.Metalness = saturate( metalness );
	m.AmbientOcclusion = saturate( occlusion );
	m.Emission = emission;
	m.TextureCoords = uv;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;

	return ShadingModelStandard::Shade( i, m );
}
#endif
