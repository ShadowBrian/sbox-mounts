// HEADER: Description = "Baldur's Gate 3 eye shader (CHAR_Eye_Parallax)";

#include "sbox/pass.slangh"
#include "sbox/common_features.slangh"

Mode( Forward );
Mode( Depth, S_MODE_DEPTH );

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

CreateInputTexture2D( RegionMask, Linear, 8, "None", "_region", ",0/,0/0", Default4( 1, 1, 1, 0 ) );
CreateInputTexture2D( ColorsMask, Linear, 8, "None", "_parts", ",0/,0/0", Default4( 1, 0.5, 0, 0 ) );
CreateInputTexture2D( IrisNormal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );

Texture2D g_tRegionMask < Channel( RGBA, Box( RegionMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tColorsMask < Channel( RGBA, Box( ColorsMask ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tIrisNormal < Channel( RGBA, Box( IrisNormal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

float3 g_vIrisColor < Default3( 0.35, 0.25, 0.15 ); >;
float3 g_vIrisSecondaryColor < Default3( 0.25, 0.18, 0.10 ); >;
float3 g_vScleraColor < Default3( 0.55, 0.48, 0.44 ); >;
float3 g_vBloodColor < Default3( 0.35, 0.04, 0.03 ); >;
float3 g_vGlowColor < Default3( 0, 0, 0 ); >;
float g_flGlowStrength < Default( 0 ); >;
bool g_bHasRegionMask < Default( 0 ); >;
bool g_bHasColorsMask < Default( 0 ); >;
bool g_bHasNormal < Default( 0 ); >;
bool g_bNormalInAlpha < Default( 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;

	// EYES_AO_Region_MSKA: R=AO, G=Sclera+Pupil, B=Iris+Sclera (0 in pupil), A=Inner dome.
	float4 region = g_bHasRegionMask ? g_tRegionMask.Sample( g_sAniso, uv ) : float4( 1, 1, 1, 0 );
	// EYES_Parts_MSKA: R=Sclera clean/vein gradient, G=Iris fibers, B=Limbal ring, A=Inner iris ring.
	float4 parts = g_bHasColorsMask ? g_tColorsMask.Sample( g_sAniso, uv ) : float4( 1, 0.5, 0, 0 );

	float pupilMask = saturate( 1.0 - region.b );
	float irisMask = saturate( region.b - region.g );
	float scleraMask = saturate( region.b * region.g );

	// Sclera with subtle blood/vein tint toward outer eyeball edges.
	float veinMask = saturate( ( 0.85 - parts.r ) * 1.4 );
	float3 sclera = lerp( g_vScleraColor, g_vBloodColor, veinMask * 0.45 );

	// Iris with radial fibers, secondary inner ring, and darker limbal border.
	float fiber = lerp( 0.55, 1.35, parts.g );
	float3 iris = lerp( g_vIrisColor, g_vIrisSecondaryColor, saturate( parts.a ) ) * fiber;
	iris *= lerp( 1.0, 0.42, saturate( parts.b ) );

	float3 albedo = sclera * scleraMask + iris * irisMask + float3( 0.005, 0.005, 0.005 ) * pupilMask;

	// Subtle iris normal detail; keep cornea smooth for crisp specular highlight.
	float3 worldNormal = normalize( i.vNormalWs );
	if ( g_bHasNormal && irisMask > 0.01 )
	{
		float4 nrm = g_tIrisNormal.Sample( g_sAniso, uv );
		float3 ts;
		if ( g_bNormalInAlpha )
		{
			ts = float3( nrm.a, nrm.g, 0 ) * 2 - 1;
			ts.z = sqrt( saturate( 1 - dot( ts.xy, ts.xy ) ) );
		}
		else
		{
			ts = nrm.rgb * 2 - 1;
		}
		ts.xy *= irisMask * 0.35;
		worldNormal = Vec3TsToWsNormalized( normalize( ts ), worldNormal, i.vTangentUWs, i.vTangentVWs );
	}

	Material m = Material::Init();
	m.Albedo = saturate( albedo );
	m.Opacity = 1.0;
	m.Normal = worldNormal;
	m.Roughness = lerp( 0.04, 0.14, scleraMask );
	m.Metalness = 0.0;
	m.AmbientOcclusion = saturate( lerp( 0.6, 1.0, region.r ) );
	m.Emission = g_vGlowColor * irisMask * g_flGlowStrength;
	m.TextureCoords = uv;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;

	return ShadingModelStandard::Shade( i, m );
}
#endif
