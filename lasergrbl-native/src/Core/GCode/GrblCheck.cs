// Part of the LaserGRBL native port. Free software under the GPLv3 or later, without any warranty. See LICENSE.md.
//
// Follows gc_execute_line in gcode.c of GRBL 1.1h (https://github.com/gnea/grbl at bfb67f0), GPLv3 or later:
// Copyright (c) 2011-2016 Sungeun K. Jeon for Gnea Research LLC, Copyright (c) 2009-2011 Simen Svale Skogsrud.

namespace Core.GCode
{
	/// <summary>Finds the lines that GRBL 1.1h refuses. tests/SimulatedGrbl records what GRBL itself says.</summary>
	public static class GrblCheck
	{
		/// <summary>GRBL's line buffer, without its end mark. Comments and spaces do not count.</summary>
		public const int MaxLineLength = 79;

		internal const byte ExpectedCommandLetter = 1;
		internal const byte BadNumberFormat = 2;
		private const byte NegativeValue = 4;
		private const byte Overflow = 11;
		private const byte UnsupportedCommand = 20;
		private const byte ModalGroupViolation = 21;
		private const byte UndefinedFeedRate = 22;
		private const byte NotAnInteger = 23;
		private const byte AxisCommandConflict = 24;
		private const byte WordRepeated = 25;
		private const byte NoAxisWords = 26;
		private const byte InvalidLineNumber = 27;
		private const byte ValueWordMissing = 28;
		private const byte UnsupportedCoordinateSystem = 29;
		private const byte G53InvalidMotionMode = 30;
		private const byte AxisWordsExist = 31;
		private const byte NoAxisWordsInPlane = 32;
		private const byte InvalidTarget = 33;
		private const byte ArcRadiusError = 34;
		private const byte NoOffsetsInPlane = 35;
		private const byte UnusedWords = 36;
		private const byte G43DynamicAxisError = 37;
		private const byte MaxValueExceeded = 38;

		private const int MaxLineNumber = 10000000;
		private const int MaxToolNumber = 255;

		private enum AxisCommand { None, NonModal, Motion, ToolLength }

		/// <summary>Checks a line.</summary>
		/// <param name="cmd">The line. Its words must have been read with <see cref="GrblCommand.BuildHelper"/>.</param>
		/// <param name="state">The state before the line.</param>
		/// <returns>The number of the first error that GRBL finds, or null if it accepts the line. Lines that start with $ are not checked.</returns>
		public static int? Check(GrblCommand cmd, GrblCommand.StatePositionBuilder state)
		{
			if (cmd.IsGrblCommand)
				return null;
			if (cmd.Command.Length > MaxLineLength && cmd.StoredLength > MaxLineLength)
				return Overflow;

			// The words, in the order of the line. In GRBL's code this is step 2.

			AxisCommand axisCommand = AxisCommand.None;
			int nonModal = 0;       // G4, G10, G28, G30, G53 or G92; for G28.1, G30.1 and G92.1 times ten plus one
			bool dynamicOffset = false;
			int motion = (int)state.MotionMode.Number; // G38.2 to G38.5 count as 38
			int plane = state.Plane;
			bool absolute = state.ABS;
			bool feedPerMinute = state.FeedPerMinute;
			decimal scale = state.UnitScale;
			uint groups = 0, values = 0;

			foreach (GrblCommand.Element word in cmd.Words)
			{
				if (word.Command == 'G' || word.Command == 'M')
				{
					int code = word.Number > -1 && word.Number < 256 ? (int)word.Number : -1;
					int hundredths = (int)Math.Round(100 * (word.Number - code), MidpointRounding.AwayFromZero);
					int group;

					if (word.Command == 'M')
					{
						if (code >= 0 && hundredths > 0) return NotAnInteger;
						switch (code)
						{
							case 0: case 1: case 2: case 30: group = 20; break;
							case 3: case 4: case 5: group = 21; break;
							case 8: case 9: group = 22; break; // M7 is a build option of GRBL that is off
							default: return UnsupportedCommand;
						}
					}
					else
					{
						switch (code)
						{
							case 10: case 28: case 30: case 92: case 4: case 53:
								if (code != 4 && code != 53 && hundredths == 0)
								{
									if (axisCommand != AxisCommand.None) return AxisCommandConflict;
									axisCommand = AxisCommand.NonModal;
								}
								group = 0;
								nonModal = code;
								if (code == 28 || code == 30 || code == 92)
								{
									if (hundredths != 0 && hundredths != 10) return UnsupportedCommand;
									if (hundredths == 10) nonModal = code * 10 + 1;
									hundredths = 0;
								}
								break;
							case 0: case 1: case 2: case 3: case 38: case 80:
								if (code != 80)
								{
									if (axisCommand != AxisCommand.None) return AxisCommandConflict;
									axisCommand = AxisCommand.Motion;
								}
								group = 1;
								motion = code;
								if (code == 38)
								{
									if (hundredths != 20 && hundredths != 30 && hundredths != 40 && hundredths != 50) return UnsupportedCommand;
									hundredths = 0;
								}
								break;
							case 17: case 18: case 19: group = 2; plane = code; break;
							case 90: case 91:
								if (hundredths == 0)
								{
									group = 3;
									absolute = code == 90;
								}
								else
								{
									group = 4;
									if (hundredths != 10 || code == 90) return UnsupportedCommand;
									hundredths = 0;
								}
								break;
							case 93: case 94: group = 5; feedPerMinute = code == 94; break;
							case 20: case 21: group = 6; scale = code == 20 ? 25.4m : 1; break;
							case 40: group = 7; break;
							case 43: case 49:
								group = 8;
								if (axisCommand != AxisCommand.None) return AxisCommandConflict;
								axisCommand = AxisCommand.ToolLength;
								if (code == 43 && hundredths != 10) return UnsupportedCommand;
								dynamicOffset = code == 43;
								hundredths = 0;
								break;
							case 54: case 55: case 56: case 57: case 58: case 59: group = 12; break;
							case 61:
								group = 13;
								if (hundredths != 0) return UnsupportedCommand;
								break;
							default: return UnsupportedCommand;
						}
						if (hundredths > 0) return NotAnInteger;
					}

					if ((groups & 1u << group) != 0) return ModalGroupViolation;
					groups |= 1u << group;
				}
				else
				{
					if ("FIJKLNPRSTXYZ".IndexOf(word.Command) < 0) return UnsupportedCommand;
					if (word.Command == 'T' && word.Number > MaxToolNumber) return MaxValueExceeded;
					if ((values & Bit(word.Command)) != 0) return WordRepeated;
					if (word.Number < 0 && "FNPTS".IndexOf(word.Command) >= 0) return NegativeValue;
					values |= Bit(word.Command);
				}
			}
			if (cmd.WordError != 0) return cmd.WordError;

			// The line as a whole. In GRBL's code this is step 3.

			uint axes = values & (Bit('X') | Bit('Y') | Bit('Z'));
			uint offsets = values & (Bit('I') | Bit('J') | Bit('K'));

			if (axes != 0 && axisCommand == AxisCommand.None) axisCommand = AxisCommand.Motion;
			if (Has(values, 'N') && Value(cmd, 'N') >= MaxLineNumber + 1) return InvalidLineNumber;

			bool feedMotion = axisCommand == AxisCommand.Motion && motion != 0 && motion != 80;
			decimal feed = Has(values, 'F') ? Value(cmd, 'F') : 0;
			if (!feedPerMinute)
			{
				if (feedMotion && !Has(values, 'F')) return UndefinedFeedRate;
			}
			else if (state.FeedPerMinute && !Has(values, 'F'))
				feed = state.F.Number;

			if (nonModal == 4)
			{
				if (!Has(values, 'P')) return ValueWordMissing;
				values &= ~Bit('P');
			}

			if (dynamicOffset && axes != Bit('Z')) return G43DynamicAxisError;

			switch (nonModal)
			{
				case 10:
					if (axes == 0) return NoAxisWords;
					if ((values & (Bit('P') | Bit('L'))) == 0) return ValueWordMissing;
					if (Has(values, 'P') && Value(cmd, 'P') >= 7) return UnsupportedCoordinateSystem;
					int l = Has(values, 'L') && Math.Abs(Value(cmd, 'L')) < 256 ? (int)Value(cmd, 'L') : 0;
					if (l != 20 && (l != 2 || Has(values, 'R'))) return UnsupportedCommand;
					values &= ~(Bit('P') | Bit('L'));
					break;
				case 92:
					if (axes == 0) return NoAxisWords;
					break;
				case 28: case 30:
					if (axes == 0) axisCommand = AxisCommand.None;
					break;
				case 53:
					if (motion != 0 && motion != 1) return G53InvalidMotionMode;
					break;
			}

			if (motion == 80)
			{
				if (axes != 0) return AxisWordsExist;
			}
			else if (feedMotion)
			{
				if (feed == 0) return UndefinedFeedRate;

				if (motion == 2 || motion == 3)
				{
					byte arc = CheckArc(cmd, state, axes, offsets, ref values, plane, absolute, scale);
					if (arc != 0) return arc;
				}
				else if (motion == 38)
				{
					if (axes == 0) return NoAxisWords;
					if (!state.PositionIsUncertain && IsAtTarget(cmd, state, absolute, scale)) return InvalidTarget;
				}
			}

			values &= ~(Bit('N') | Bit('F') | Bit('S') | Bit('T'));
			if (axisCommand != AxisCommand.None) values &= ~axes;
			return values != 0 ? UnusedWords : null;
		}

		private static byte CheckArc(GrblCommand cmd, GrblCommand.StatePositionBuilder state, uint axes, uint offsets, ref uint values, int plane, bool absolute, decimal scale)
		{
			(char axis0, char axis1, char offset0, char offset1) = plane switch
			{
				17 => ('X', 'Y', 'I', 'J'),
				18 => ('Z', 'X', 'K', 'I'),
				_ => ('Y', 'Z', 'J', 'K'),
			};
			if (axes == 0) return NoAxisWords;
			if ((axes & (Bit(axis0) | Bit(axis1))) == 0) return NoAxisWordsInPlane;

			decimal x = Distance(cmd, state, axis0, absolute, scale);
			decimal y = Distance(cmd, state, axis1, absolute, scale);

			// The target can only be checked if the position is known. If it is wrong, GRBL stops the job itself.
			bool known = !state.PositionIsUncertain;

			if ((values & Bit('R')) != 0)
			{
				values &= ~Bit('R');
				if (known && IsAtTarget(cmd, state, absolute, scale)) return InvalidTarget;
				decimal r = Value(cmd, 'R') * scale;
				if (known && 4 * r * r - x * x - y * y < 0) return ArcRadiusError;
			}
			else
			{
				if ((offsets & (Bit(offset0) | Bit(offset1))) == 0) return NoOffsetsInPlane;
				values &= ~offsets;

				double i = (double)(Offset(cmd, offset0) * scale), j = (double)(Offset(cmd, offset1) * scale);
				double startRadius = Math.Sqrt(i * i + j * j);
				double endRadius = Math.Sqrt(((double)x - i) * ((double)x - i) + ((double)y - j) * ((double)y - j));
				double difference = Math.Abs(endRadius - startRadius);
				if (known && difference > 0.005 && (difference > 0.5 || difference > 0.001 * startRadius)) return InvalidTarget;
			}
			return 0;
		}

		private static bool IsAtTarget(GrblCommand cmd, GrblCommand.StatePositionBuilder state, bool absolute, decimal scale)
		{ return Distance(cmd, state, 'X', absolute, scale) == 0 && Distance(cmd, state, 'Y', absolute, scale) == 0 && Distance(cmd, state, 'Z', absolute, scale) == 0; }

		/// <summary>How far the line moves an axis, in mm.</summary>
		private static decimal Distance(GrblCommand cmd, GrblCommand.StatePositionBuilder state, char axis, bool absolute, decimal scale)
		{
			(GrblCommand.Element? word, decimal position, decimal origin) = axis switch
			{
				'X' => (cmd.X, state.X.Number, state.WcoX),
				'Y' => (cmd.Y, state.Y.Number, state.WcoY),
				_ => (cmd.Z, state.Z.Number, state.WcoZ),
			};
			if (word == null) return 0;
			return absolute ? word.Number * scale + origin - position : word.Number * scale;
		}

		private static decimal Offset(GrblCommand cmd, char letter)
		{ return (letter == 'I' ? cmd.I : letter == 'J' ? cmd.J : cmd.K)?.Number ?? 0; }

		private static decimal Value(GrblCommand cmd, char letter)
		{
			foreach (GrblCommand.Element word in cmd.Words)
				if (word.Command == letter) return word.Number;
			return 0;
		}

		private static bool Has(uint values, char letter)
		{ return (values & Bit(letter)) != 0; }

		private static uint Bit(char letter)
		{ return 1u << (letter - 'A'); }
	}
}
