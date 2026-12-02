HEADER
{
	Description = "Brütal Legend material shader with Source 2 standard shading, gloss, roughness, metalness, and emission";
}

FEATURES
{
	#include "common/features.hlsl"
}

MODES
{
	Forward();
	Depth();
}

COMMON
{
	#include "common/shared.hlsl"
}

struct VertexInput
{
	#include "common/vertexinput.hlsl"
};

struct PixelInput
{
	#include "common/pixelinput.hlsl"
};

VS
{
	#include "common/vertex.hlsl"

	PixelInput MainVs( VertexInput v )
	{
		PixelInput i = ProcessVertex( v );
		return FinalizeVertex( i );
	}
}

PS
{
	#include "common/pixel.hlsl"

	BoolAttribute( alphatest, true );
	RenderState( CullMode, NONE );

	SamplerState g_sSampler0 < Filter( Anisotropic ); AddressU( WRAP ); AddressV( WRAP ); >;

	CreateInputTexture2D( Color, Srgb, 8, "None", "_color", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	Texture2D g_tColor < Channel( RGBA, Box( Color ), Srgb ); OutputFormat( DXT5 ); SrgbRead( true ); >;

	CreateInputTexture2D( Normal, Linear, 8, "NormalizeNormal", "_normal", ",0/,0/0", Default4( 0.5, 0.5, 1, 1 ) );
	Texture2D g_tNormal < Channel( RGBA, Box( Normal ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

	CreateInputTexture2D( Gloss, Linear, 8, "None", "_gloss", ",0/,0/0", Default4( 1.00, 1.00, 1.00, 1.00 ) );
	Texture2D g_tGloss < Channel( RGBA, Box( Gloss ), Linear ); OutputFormat( DXT5 ); SrgbRead( false ); >;

	float g_flRoughness     < Default( 0.5 ); >;
	float g_flMetalness     < Default( 0.0 ); >;
	float g_flEmission      < Default( 0.0 ); >;
	float g_flAlphaTest     < Default( 0.0 ); >;
	float3 g_vColorTint     < Default3( 1.0, 1.0, 1.0 ); >;
	float g_flHasNormal     < Default( 0.0 ); >;
	float g_bDxt5nm         < Default( 0.0 ); >;
	float g_flHasGloss      < Default( 0.0 ); >;
	float g_flDiffuseTiling < Default( 1.0 ); >;
	float g_flNormalTiling  < Default( 1.0 ); >;
	float g_flNormalScale   < Default( 1.0 ); >;
	float g_flGlossTiling   < Default( 1.0 ); >;
	float g_flNormalUseAlpha < Default( 0.0 ); >;

	float4 MainPs( PixelInput i, bool bIsFrontFace : SV_IsFrontFace ) : SV_Target0
	{
		Material m = Material::Init( i );

		float2 uv = i.vTextureCoords.xy;
		float4 texColor = Tex2DS( g_tColor, g_sSampler0, uv * g_flDiffuseTiling );

		if ( g_flAlphaTest > 0.0f )
		{
			clip( texColor.a - g_flAlphaTest );
		}

		float3 baseNormal = normalize( i.vNormalWs );
		if ( !bIsFrontFace )
			baseNormal = -baseNormal;

		float3 worldNormal = baseNormal;
		if ( g_flHasNormal > 0.5f && g_flNormalScale > 0.001f )
		{
			float4 nSample = Tex2DS( g_tNormal, g_sSampler0, uv * g_flNormalTiling );
			float3 nTS;
			if ( g_bDxt5nm > 0.5f )
			{
				nTS.x = nSample.a * 2.0 - 1.0;
				nTS.y = nSample.g * 2.0 - 1.0;
			}
			else
			{
				nTS.xy = nSample.xy * 2.0 - 1.0;
			}

			float nStrength = g_flNormalScale * ( g_flNormalUseAlpha > 0.5f ? texColor.a : 1.0f );
			nTS.xy *= nStrength;
			nTS.z = sqrt( saturate( 1.0 - dot( nTS.xy, nTS.xy ) ) );

			worldNormal = normalize( TransformNormal( nTS, baseNormal, i.vTangentUWs, i.vTangentVWs ) );
		}

		float metalness = saturate( g_flMetalness );
		float roughness = saturate( g_flRoughness );
		if ( g_flHasGloss > 0.5f )
		{
			float gloss = Tex2DS( g_tGloss, g_sSampler0, uv * g_flGlossTiling ).r;
			float matteR = lerp( max( roughness, 0.78f ), 0.42f, metalness );
			float shinyR = lerp( max( roughness * 0.4f, 0.12f ), max( roughness, 0.04f ), metalness );
			roughness = lerp( matteR, shinyR, gloss );
		}

		m.Albedo = texColor.rgb * g_vColorTint;
		m.Normal = worldNormal;
		m.WorldTangentU = i.vTangentUWs;
		m.WorldTangentV = i.vTangentVWs;
		m.TextureCoords = uv;

		m.Roughness = saturate( roughness );
		m.Metalness = metalness;
		m.Emission = texColor.rgb * g_flEmission;
		m.AmbientOcclusion = 1.0f;
		m.TintMask = 1.0f;
		m.Opacity = 1.0f;
		m.Transmission = 0.0f;

		return ShadingModelStandard::Shade( i, m );
	}
}
