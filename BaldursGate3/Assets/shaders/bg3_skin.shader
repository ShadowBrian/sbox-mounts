// Baldur's Gate 3 character skin surface shader:
// HMVY optical pigment absorption + CLEA (Cavity/Lips/Eyebrows/AO) + tiled DetailNormal pores
// + s&box Preintegrated Subsurface Scattering, Two-Lobe Specular, AO Color Bleed, and Transmission.
import sbox.surface.v1;

[Features( FeatureSet.None ), Subsurface( SubsurfaceModel.Preintegrated ), Transmissive, AmbientOcclusionColorBleed, TwoLobeSpecular, VertexLayout( VertexLayout.Sbox )]
public struct Bg3Skin : ISurface
{
	[Sampler( Filter.Anisotropic, Address.Wrap )] SamplerState g_AnisoWrap;
	[Sampler( Filter.Trilinear, Address.Wrap )] SamplerState g_TrilinearWrap;

	// Pre-integrated skin diffuse falloff LUT shipped with s&box.
	[Srgb( false ), Input( Inputs.DiffuseFalloff, "Lookup Textures" ), InputSpace( Inputs.DiffuseFalloff, ColorSpace.Srgb ), Suffix( Inputs.DiffuseFalloff, "_diffusewarp" ), InputDefault( Inputs.DiffuseFalloff, 0.5, 0.5, 0.5 ), InputFile( Inputs.DiffuseFalloff, "materials/default/default_skin_diffusewarp.tga" ), Pack( TextureFormat.RGBA8888 ), Channel( Mask.RGB, Inputs.DiffuseFalloff )] Texture2D DiffuseFalloff;

	[Group( "BG3 Skin" )] Texture2D Hmvy;
	[Group( "BG3 Skin" )] Texture2D Clea;
	[Group( "BG3 Skin" )] Texture2D Normal;
	[Group( "BG3 Skin" )] Texture2D DetailNormal;

	[Group( "Pigments" )] float3 MelaninColor = float3( 0.05, 0.02, 0.01 );
	[Group( "Pigments" )] float3 HemoglobinColor = float3( 0.65, 0.01, 0.01 );
	[Group( "Pigments" )] float3 VeinColor = float3( 0.00, 0.27, 0.59 );
	[Group( "Pigments" )] float3 YellowingColor = float3( 1.00, 0.80, 0.19 );
	[Group( "Pigments" )] float3 EyebrowColor = float3( 0.05, 0.03, 0.02 );
	[Group( "Pigments" )] float3 LipsColor = float3( 0.55, 0.18, 0.16 );

	[Group( "Amounts" )] float MelaninAmount = 0.30;
	[Group( "Amounts" )] float MelaninRemovalAmount = 0.0;
	[Group( "Amounts" )] float MelaninDarkThreshold = 0.90;
	[Group( "Amounts" )] float MelaninDarkMultiplier = 2.0;
	[Group( "Amounts" )] float HemoglobinAmount = 0.75;
	[Group( "Amounts" )] float VeinAmount = 0.50;
	[Group( "Amounts" )] float YellowingAmount = 0.25;
	[Group( "Amounts" )] float DetailNormalTiling = 15.0;

	[Group( "Flags" )] bool HasHmvy = false;
	[Group( "Flags" )] bool HasClea = false;
	[Group( "Flags" )] bool HasNormal = false;
	[Group( "Flags" )] bool NormalInAlpha = true;
	[Group( "Flags" )] bool HasDetailNormal = false;
	[Group( "Flags" )] bool DetailNormalInAlpha = true;

	static float3 DecodeNormal( float4 nrm, bool inAlpha )
	{
		float3 ts;
		if ( inAlpha )
		{
			ts = float3( nrm.a, nrm.g, 0 ) * 2.0 - 1.0;
			ts.z = sqrt( saturate( 1.0 - dot( ts.xy, ts.xy ) ) );
		}
		else
		{
			ts = nrm.rgb * 2.0 - 1.0;
		}
		return normalize( ts );
	}

	public void Evaluate( SurfaceInput i, inout SurfaceOutput o )
	{
		float2 uv = i.Uv;

		// HMVY: R=Hemoglobin, G=Melanin, B=Vein, A=Yellowing.
		float4 hmvy = HasHmvy ? i.Sample( Hmvy, uv, g_AnisoWrap ) : float4( 0.30, 0.65, 0.15, 0.20 );
		// CLEA: R=Cavity/Pores, G=Eyebrows, B=Lips, A=Ambient Occlusion.
		float4 clea = HasClea ? i.Sample( Clea, uv, g_AnisoWrap ) : float4( 1.0, 0.0, 0.0, 1.0 );

		// 1. Melanin density with BG3 DarkThreshold/DarkMultiplier (freckles, moles, Githyanki spots).
		float melDensity = hmvy.g + max( 0.0, hmvy.g - MelaninDarkThreshold ) * MelaninDarkMultiplier * 0.45;

		// 2. Optical pigment absorption from warm unpigmented dermis.
		float3 skin = float3( 0.94, 0.89, 0.84 );
		skin *= lerp( float3( 1, 1, 1 ), YellowingColor, saturate( hmvy.a * YellowingAmount * 0.40 ) );
		skin *= pow( max( HemoglobinColor, 0.025 ), hmvy.r * HemoglobinAmount * 0.25 );
		// Subtle vascular undertone (lerp instead of aggressive pow so high VeinAmount doesn't turn fair skin blue).
		float3 veinTint = lerp( float3( 0.60, 0.78, 0.88 ), VeinColor, 0.55 );
		skin *= lerp( float3( 1, 1, 1 ), veinTint, saturate( hmvy.b * VeinAmount * 0.28 ) );
		skin *= pow( max( MelaninColor, 0.004 ), melDensity * MelaninAmount * 0.88 );

		// 3. CLEA structural & facial feature layers (R=Cavity, G=Eyebrows, B=Lips, A=AO).
		float cavity = HasClea ? saturate( clea.r ) : 1.0;
		float browMask = HasClea ? saturate( clea.g ) : 0.0;
		float lipMask = HasClea ? saturate( clea.b ) : 0.0;
		float bakedAo = HasClea ? saturate( clea.a ) : 1.0;

		// Micro-pore cavity darkening.
		skin *= lerp( 0.76, 1.0, cavity );
		// Natural lip tinting (blending toward rosy hemoglobin/lip color).
		float3 lipTarget = lerp( skin * float3( 0.94, 0.58, 0.56 ), LipsColor, 0.25 );
		skin = lerp( skin, lipTarget, lipMask * 0.65 );
		// Eyebrows painted from CLEA.g.
		skin = lerp( skin, EyebrowColor, browMask * 0.88 );

		// 4. Normals: crisp base + tiled DetailNormal pores for specular, blurred base normal for SSS wrap.
		float3 baseTs = float3( 0, 0, 1 );
		float3 blurTs = float3( 0, 0, 1 );
		if ( HasNormal )
		{
			baseTs = DecodeNormal( i.Sample( Normal, uv, g_AnisoWrap ), NormalInAlpha );
			float blurMip = max( i.MipLevel( Normal ), 1.5 );
			blurTs = DecodeNormal( i.SampleLevel( Normal, uv, blurMip, g_TrilinearWrap ), NormalInAlpha );
		}

		float3 fineTs = baseTs;
		if ( HasDetailNormal )
		{
			float tiling = DetailNormalTiling > 0.1 ? DetailNormalTiling : 15.0;
			float3 detailTs = DecodeNormal( i.Sample( DetailNormal, uv * tiling, g_AnisoWrap ), DetailNormalInAlpha );
			fineTs = normalize( float3( baseTs.xy + detailTs.xy * 0.50, baseTs.z * detailTs.z ) );
		}

		o.Normal = ( HasNormal || HasDetailNormal ) ? i.ToWorld( fineTs ) : i.Normal;
		o.SssNormal = HasNormal ? i.ToWorld( blurTs ) : i.Normal;

		// 5. Subsurface scattering, dual-lobe specular, warm AO bleed, and subtle thin-part transmission.
		float sssMask = saturate( 1.0 - browMask * 0.90 );
		o.SssCurvatureScale = 0.85;
		o.SssFalloff = DiffuseFalloff;
		o.SssMask = sssMask;

		float skinRoughness = lerp( 0.56, 0.40, cavity );
		skinRoughness = lerp( skinRoughness, 0.28, lipMask * 0.70 );
		skinRoughness = lerp( skinRoughness, 0.78, browMask * 0.85 );

		o.Albedo = saturate( skin );
		o.Opacity = 1.0;
		o.Metalness = 0.0;
		o.Roughness = skinRoughness;
		o.SecondLobeRoughness = 0.22;
		o.TwoLobeSpecularRatio = 0.12 * sssMask;

		o.AmbientOcclusion = saturate( bakedAo * lerp( 0.65, 1.0, cavity ) );
		o.AmbientOcclusionColorBleed = lerp( float3( 1, 1, 1 ), float3( 1, 1, 1 ) - float3( 0.35, 0.14, 0.11 ), sssMask );
		o.AmbientOcclusionDirectDiffuse = 0.90;
		o.AmbientOcclusionDirectSpecular = 1.0;

		o.Transmission = float3( 0.10, 0.025, 0.008 ) * sssMask;
		o.TransmissiveFalloff = float3( 1.2, 1.2, 1.2 );
	}
}
