// A C# port of the BitKnit2 decoder, MIT licensed; see LICENSE.txt in this folder.

using System;

namespace BaldursGate3.Formats;

/// <summary>
/// Decoder for BitKnit2, the entropy codec Granny 3D uses for compressed sections
/// (compression type 4 in a GR2 section header).
/// </summary>
internal sealed class BitKnit2
{
	const int FrequencyBits = 15;
	const int FrequencyScale = 1 << FrequencyBits;
	const int AdaptationInterval = 1024;
	const int RefillThreshold = 1 << 16;
	const int QuantumLength = 1 << 16;
	const ushort Magic = 0x75b1;

	readonly byte[] _source;
	int _read;
	uint _state1, _state2;

	readonly ProbabilityModel[] _commandModels;
	readonly ProbabilityModel[] _cacheModels;
	readonly ProbabilityModel _offsetModel;

	readonly uint[] _cacheEntries = new uint[8];
	int _order = 0x76543210;
	int _copyOffset = 1;

	BitKnit2( byte[] source )
	{
		_source = source;
		_commandModels = new[] { NewModel( 300, 36 ), NewModel( 300, 36 ), NewModel( 300, 36 ), NewModel( 300, 36 ) };
		_cacheModels = new[] { NewModel( 40, 0 ), NewModel( 40, 0 ), NewModel( 40, 0 ), NewModel( 40, 0 ) };
		_offsetModel = NewModel( 21, 0 );

		for ( var i = 0; i < _cacheEntries.Length; i++ )
			_cacheEntries[i] = 1;
	}

	ProbabilityModel NewModel( int size, int minProbable ) => new( this, size, minProbable );

	/// <summary>Decompresses a BitKnit2 stream into exactly <paramref name="length"/> bytes.</summary>
	public static byte[] Decompress( byte[] source, int length )
	{
		ArgumentNullException.ThrowIfNull( source );

		var decoder = new BitKnit2( source );
		if ( decoder.ReadWord() != Magic )
			throw new InvalidDataException( "Not a BitKnit2 stream." );

		var output = new byte[length];
		var written = 0;

		while ( written < output.Length )
			decoder.DecodeQuantum( output, ref written );

		if ( decoder._state1 != RefillThreshold || decoder._state2 != RefillThreshold )
			throw new InvalidDataException( "BitKnit2 stream ended with a bad rANS state." );

		return output;
	}

	void DecodeQuantum( byte[] output, ref int written )
	{
		var boundary = Math.Min( output.Length, ( written & ~0xffff ) + QuantumLength );

		// A zero word where the stream should start means this quantum is stored raw.
		if ( PeekWord() == 0 )
		{
			_read += 2;
			var available = ( _source.Length - _read ) / 2;
			var count = Math.Min( available * 2, boundary - written );
			Array.Copy( _source, _read, output, written, count );
			written += count;
			_read += count / 2;
			return;
		}

		ReadInitialState();

		if ( written == 0 )
			output[written++] = (byte)PopBits( 8 );

		while ( written < boundary )
		{
			var model = written & 3;
			var command = PopModel( _commandModels[model] );

			if ( command < 256 )
			{
				output[written] = (byte)( command + output[written - _copyOffset] );
				written++;
			}
			else
			{
				DecodeCopy( command, model, output, ref written );
			}
		}

		if ( _state1 != RefillThreshold || _state2 != RefillThreshold )
			throw new InvalidDataException( "BitKnit2 quantum ended with a bad rANS state." );
	}

	void DecodeCopy( int command, int model, byte[] output, ref int written )
	{
		int length;

		if ( command < 288 )
		{
			length = command - 254;
		}
		else
		{
			var bits = command - 287;
			length = ( 1 << bits ) + (int)PopBits( bits ) + 32;
		}

		var reference = PopModel( _cacheModels[model] );
		int offset;

		if ( reference < 8 )
		{
			offset = (int)UseCache( reference );
		}
		else
		{
			var lengthCode = PopModel( _offsetModel );
			var low = PopBits( lengthCode % 16 );

			if ( lengthCode >= 16 )
				low = ( low << 16 ) | ReadWord();

			offset = ( 32 << lengthCode ) + (int)( low << 5 ) - 32 + ( reference - 7 );
			InsertCache( (uint)offset );
		}

		if ( offset > written )
			throw new InvalidDataException( "BitKnit2 copy offset reaches before the output." );

		if ( length > output.Length - written )
			throw new InvalidDataException( "BitKnit2 copy length runs past the output." );

		_copyOffset = offset;

		for ( var i = 0; i < length; i++ )
		{
			output[written] = output[written - offset];
			written++;
		}
	}

	/// <summary>Reads the per-quantum rANS seed, split across both states.</summary>
	void ReadInitialState()
	{
		uint merged = (uint)( ReadWord() << 16 ) | ReadWord();
		var split = (int)( merged & 0xf );
		merged >>= 4;

		Refill( ref merged );

		var state1 = merged >> split;
		Refill( ref state1 );

		var state2 = ( merged << 16 ) | ReadWord();
		state2 &= ( 1u << ( 16 + split ) ) - 1;
		state2 |= 1u << ( 16 + split );

		_state1 = state1;
		_state2 = state2;
	}

	/// <summary>Decodes a symbol from the current state, then hands over to the other stream.</summary>
	int PopModel( ProbabilityModel model )
	{
		var symbol = model.Decode( ref _state1 );
		Exchange();

		return symbol;
	}

	uint PopBits( int count )
	{
		var value = _state1 & ( ( 1u << count ) - 1 );
		_state1 >>= count;
		Refill( ref _state1 );
		Exchange();

		return value;
	}

	void Refill( ref uint state )
	{
		if ( state < RefillThreshold )
			state = ( state << 16 ) | ReadWord();
	}

	/// <summary>The two rANS streams take turns, one per decode operation.</summary>
	void Exchange() => (_state1, _state2) = (_state2, _state1);

	ushort ReadWord()
	{
		if ( _read + 1 >= _source.Length )
			throw new InvalidDataException( "BitKnit2 stream ended inside a word." );

		var word = (ushort)( _source[_read] | ( _source[_read + 1] << 8 ) );
		_read += 2;

		return word;
	}

	ushort PeekWord()
	{
		if ( _read + 1 >= _source.Length )
			throw new InvalidDataException( "BitKnit2 stream ended inside a word." );

		return (ushort)( _source[_read] | ( _source[_read + 1] << 8 ) );
	}

	/// <summary>Returns the cached offset at <paramref name="index"/> and moves it to the front.</summary>
	uint UseCache( int index )
	{
		var slot = ( _order >> ( index * 4 ) ) & 0xf;
		var mask = ( 16 << ( index * 4 ) ) - 1;
		_order = ( _order & ~mask ) | ( ( ( _order << 4 ) | slot ) & mask );

		return _cacheEntries[slot];
	}

	/// <summary>Inserts a new offset as second to last, leaving the front slots to reuse alone.</summary>
	void InsertCache( uint offset )
	{
		_cacheEntries[( _order >> 28 ) & 0xf] = _cacheEntries[( _order >> 24 ) & 0xf];
		_cacheEntries[( _order >> 24 ) & 0xf] = offset;
	}

	/// <summary>A semi-adaptive probability table, rebuilt every <see cref="AdaptationInterval"/> symbols.</summary>
	sealed class ProbabilityModel
	{
		const int LookupBits = 10;
		const int LookupShift = FrequencyBits - LookupBits;

		readonly BitKnit2 _decoder;
		readonly int _size;
		readonly int _frequencyIncrement;
		readonly int _lastIncrement;
		readonly ushort[] _sums;
		readonly int[] _accumulated;
		readonly ushort[] _lookup = new ushort[1 << LookupBits];
		int _counter;

		public ProbabilityModel( BitKnit2 decoder, int size, int minProbable )
		{
			_decoder = decoder;
			_size = size;
			_sums = new ushort[size + 1];
			_accumulated = new int[size];

			var equal = size - minProbable;
			for ( var i = 0; i < equal; i++ )
				_sums[i] = (ushort)( ( FrequencyScale - minProbable ) * i / equal );

			for ( var i = equal; i <= size; i++ )
				_sums[i] = (ushort)( FrequencyScale - size + i );

			for ( var i = 0; i < size; i++ )
				_accumulated[i] = 1;

			_frequencyIncrement = ( FrequencyScale - size ) / AdaptationInterval;
			_lastIncrement = 1 + FrequencyScale - size - _frequencyIncrement * AdaptationInterval;

			RebuildLookup();
		}

		public int Decode( ref uint state )
		{
			var code = (int)( state & ( FrequencyScale - 1 ) );

			var symbol = _lookup[code >> LookupShift];
			while ( code >= _sums[symbol + 1] )
				symbol++;

			var frequency = _sums[symbol + 1] - _sums[symbol];
			state = ( state >> FrequencyBits ) * (uint)frequency + (uint)( code - _sums[symbol] );
			_decoder.Refill( ref state );

			Observe( symbol );

			return symbol;
		}

		void Observe( int symbol )
		{
			_accumulated[symbol] += _frequencyIncrement;

			if ( ++_counter < AdaptationInterval )
				return;

			_counter = 0;
			_accumulated[symbol] += _lastIncrement;

			uint running = 0;
			for ( var i = 1; i <= _size; i++ )
			{
				running += (uint)_accumulated[i - 1];

				// The half step wraps in 32-bit unsigned arithmetic before the truncation
				// to 16 bits, which differs from signed division when the gap is odd.
				var half = ( running - _sums[i] ) / 2;
				_sums[i] = (ushort)( _sums[i] + half );
				_accumulated[i - 1] = 1;
			}

			RebuildLookup();
		}

		void RebuildLookup()
		{
			var code = 0;
			var symbol = 0;
			var next = (int)_sums[1];

			while ( code < FrequencyScale )
			{
				if ( code < next )
				{
					_lookup[code >> LookupShift] = (ushort)symbol;
					code += 1 << LookupShift;
				}
				else
				{
					symbol++;
					next = _sums[symbol + 1];
				}
			}
		}
	}
}
