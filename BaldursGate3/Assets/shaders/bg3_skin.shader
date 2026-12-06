// HEADER: Description = "Baldur's Gate 3 character skin shader (CHAR_Skin Beer-Lambert HMVY/CLEA)";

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

CreateInputTexture2D( Hmvy, Linear, 8, "None", "_hmvy", ",0/,0/0", Default4( 0.2, 0.2, 0, 0.1 ) );
CreateInputTexture2D( Clea, Linear, 8, "None", "_clea", ",0/,0/0", Default4( 1, 0, 0, 0.5 ) );
CreateInputTexture2D( Normal, Linear, 8, "None", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );

Texture2D g_tHmvy < Channel( RGBA, Box( Hmvy ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tClea < Channel( RGBA, Box( Clea ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;
Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

float3 g_vMelaninColor < Default3( 0.05, 0.02, 0.01 ); >;
float3 g_vHemoglobinColor < Default3( 0.65, 0.01, 0.01 ); >;
float3 g_vVeinColor < Default3( 0.00, 0.27, 0.59 ); >;
float3 g_vYellowingColor < Default3( 1.00, 0.80, 0.19 ); >;
float g_flMelaninAmount < Default( 0.25 ); >;
float g_flHemoglobinAmount < Default( 0.70 ); >;
float g_flVeinAmount < Default( 0.45 ); >;
float g_flYellowingAmount < Default( 0.25 ); >;
bool g_bHasHmvy < Default( 0 ); >;
bool g_bHasClea < Default( 0 ); >;
bool g_bHasNormal < Default( 0 ); >;
bool g_bNormalInAlpha < Default( 1 ); >;

[shader( "pixel" )] float4 MainPs( PixelInput i ) : SV_Target0
{
	float2 uv = i.vTextureCoords.xy;

	// HMVY: R=Hemoglobin, G=Melanin, B=Vein, A=Yellowing.
	float4 hmvy = g_bHasHmvy ? g_tHmvy.Sample( g_sAniso, uv ) : float4( 0.2, 0.25, 0.1, 0.15 );
	// CLEA: R=Cavity/AO, G=Lips, B=Eye/Shadow, A=Roughness.
	float4 clea = g_bHasClea ? g_tClea.Sample( g_sAniso, uv ) : float4( 1, 0, 0, 0.48 );

	// Physically-inspired Beer-Lambert pigment absorption from unpigmented dermis.
	// Pigment vectors encode optical transmittance: e.g. Githyanki (0.04,0.06,0.00) -> olive-green,
	// Tiefling (0.06,0.00,0.00) -> crimson-red, Human (0.04,0.01,0.01) -> warm peach/tan.
	float3 skin = float3( 0.94, 0.90, 0.87 );
	skin *= pow( max( g_vYellowingColor, 0.004 ), hmvy.a * g_flYellowingAmount * 0.50 );
	skin *= pow( max( g_vHemoglobinColor, 0.004 ), hmvy.r * g_flHemoglobinAmount * 0.28 );
	skin *= pow( max( g_vVeinColor, 0.004 ), hmvy.b * g_flVeinAmount * 0.32 );
	skin *= pow( max( g_vMelaninColor, 0.004 ), hmvy.g * g_flMelaninAmount * 0.85 );

	// Subtle lip tint from CLEA.g.
	skin = lerp( skin, skin * float3( 0.90, 0.58, 0.55 ), saturate( clea.g ) * 0.45 );

	float3 worldNormal = normalize( i.vNormalWs );
	if ( g_bHasNormal )
	{
		float4 nrm = g_tNormal.Sample( g_sAniso, uv );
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
		worldNormal = Vec3TsToWsNormalized( normalize( ts ), worldNormal, i.vTangentUWs, i.vTangentVWs );
	}

	Material m = Material::Init();
	m.Albedo = saturate( skin );
	m.Opacity = 1.0;
	m.Normal = worldNormal;
	m.Roughness = clamp( g_bHasClea ? lerp( 0.35, 0.65, clea.a ) : 0.48, 0.25, 0.85 );
	m.Metalness = 0.0;
	m.AmbientOcclusion = saturate( g_bHasClea ? lerp( 0.55, 1.0, clea.r ) : 1.0 );
	m.TextureCoords = uv;
	m.WorldTangentU = i.vTangentUWs;
	m.WorldTangentV = i.vTangentVWs;

	return ShadingModelStandard::Shade( i, m );
}
#endif
