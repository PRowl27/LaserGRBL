//Copyright (c) 2016-2021 Diego Settimi - https://github.com/arkypita/

// This program is free software; you can redistribute it and/or modify  it under the terms of the GPLv3 General Public License as published by  the Free Software Foundation; either version 3 of the License, or (at  your option) any later version.
// This program is distributed in the hope that it will be useful, but  WITHOUT ANY WARRANTY; without even the implied warranty of  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GPLv3  General Public License for more details.
// You should have received a copy of the GPLv3 General Public License  along with this program; if not, write to the Free Software  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307,  USA. using System;

// Modified 2026-12-30 for the LaserGRBL native port. Based on LaserGRBL/GrblCommand.cs at upstream commit 1f9337b.
// Changed: upper-casing no longer depends on the system language (defect D4). IsSetConf contains the check that upstream
// has in GrblConfST, in Core/GrblCore.cs.
// Changed 2026-12-31: lines are read as GRBL 1.1h reads them, which fixes the defects D1, D5, D9 and D10. See
// docs/planning/phases/02c-parser-corrections.md.
// Left out: controller responses (Phase 04), command log and preview members (Phases 03 and 04).

namespace Core.GCode
{
	public partial class GrblCommand : ICloneable
	{
		public class Element
		{
			protected Char mCommand;
			protected Decimal mNumber;

			public static implicit operator Element(string value)
			{return new Element(value[0], decimal.Parse(value.Substring(1), System.Globalization.CultureInfo.InvariantCulture));}

			public Element(Char Command, Decimal Number)
			{
				mCommand = Command;
				mNumber = Number;
			}

			public Char Command
			{ get { return mCommand; } }

			public Decimal Number
			{ get { return mNumber; } }

			public override string ToString()
			{ return Command + Number.ToString(System.Globalization.CultureInfo.InvariantCulture); }

			public override bool Equals(object? obj)
			{
				Element? o = obj as Element;
				return o != null && o.mCommand == mCommand && o.mNumber == mNumber;
			}

			public override int GetHashCode()
			{return mCommand.GetHashCode() ^ mNumber.GetHashCode();}

			//internal void SetNumber(decimal p)
			//{mNumber = p;}
		}

		private string mLine;
		private TimeSpan mTimeOffset;
		private List<Element>? mHelper; //the words, in the order of the line
		private byte mWordError; //what stopped the reading of words, 0 if nothing did
		private byte mError;
		private int mRepeatCount;

		public GrblCommand(string line, int repeat = 0, bool preservecase = false)
		{
			mLine = line.Trim();
			if (!preservecase) mLine = mLine.ToUpperInvariant();
			mRepeatCount = repeat;
		}

		public GrblCommand(IEnumerable<Element> elements)
		{
			mLine = "";
			foreach (GrblCommand.Element e in elements)
				mLine = mLine + e.ToString() + " ";
			mLine = mLine.ToUpperInvariant().Trim();
		}

		public GrblCommand(Element first, GrblCommand toappend)
		{
			mLine = string.Format("{0} {1}", first, toappend.mLine).ToUpperInvariant().Trim();
		}

		public bool JustBuilt
		{ get { return mHelper != null; } }

		public void BuildHelper()
		{
			if (JustBuilt) //just built!
				return;

			mHelper = new List<Element>(4);
			mWordError = 0;

			if (IsGrblCommand) //do not parse grbl command set
				return;

			mLine = RemoveComments(mLine);
			ReadWords();
		}

		private static string RemoveComments(string line)
		{
			if (line.IndexOfAny(CommentStart) < 0 && !line.Contains("  "))
				return line;

			bool comment = false;
			bool oldspace = false;
			System.Text.StringBuilder sb = new System.Text.StringBuilder();

			foreach (char c in line)
			{
				if (c == ';' && !comment) //from here to the end of the line. Inside parentheses it means nothing
					break;

				if (c == '(')
					comment = true;

				bool space = c == ' ';
				if (!comment && !(space && oldspace))
					sb.Append(c);
				oldspace = space;

				if (c == ')')
					comment = false;
			}
			return sb.ToString();
		}

		private static readonly char[] CommentStart = { '(', ';' };

		//Reads pairs of letter and number up to the first mistake, as GRBL does (gcode.c and read_float in nuts_bolts.c)
		private void ReadWords()
		{
			int pos = 0;
			while (Skip(ref pos))
			{
				char letter = mLine[pos++];
				if (letter >= 'a' && letter <= 'z') //only when the case is preserved
					letter = (char)(letter - 'a' + 'A');
				if (letter < 'A' || letter > 'Z')
				{
					mWordError = GrblCheck.ExpectedCommandLetter;
					return;
				}
				if (!ReadNumber(ref pos, out decimal number))
				{
					mWordError = GrblCheck.BadNumberFormat;
					return;
				}
				if (letter == 'G' || letter == 'M') //GRBL reads G1.001 as G1
					number = Math.Round(number, 2, MidpointRounding.AwayFromZero);
				mHelper!.Add(new Element(letter, number));
			}
		}

		//GRBL ignores spaces, control characters and slashes, even inside a number
		private static bool IsIgnored(char c)
		{ return c <= ' ' || c == '/'; }

		private bool Skip(ref int pos)
		{
			while (pos < mLine.Length && IsIgnored(mLine[pos]))
				pos++;
			return pos < mLine.Length;
		}

		private bool ReadNumber(ref int pos, out decimal number)
		{
			Span<char> text = stackalloc char[MaxNumberLength];
			int length = 0;
			bool digits = false, point = false;

			for (bool first = true; Skip(ref pos); first = false, pos++)
			{
				char c = mLine[pos];
				if (c >= '0' && c <= '9')
					digits = true;
				else if (c == '.' && !point)
					point = true;
				else if (!first || (c != '-' && c != '+'))
					break;

				if (length < MaxNumberLength) //GRBL refuses longer lines anyway
					text[length++] = c;
			}

			number = 0;
			return digits
				&& decimal.TryParse(text.Slice(0, length), System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out number)
				&& Math.Abs(number) < MaxNumber;
		}

		private const int MaxNumberLength = GrblCheck.MaxLineLength;

		//No machine is this large. GRBL accepts such numbers, but positions calculated from them could overflow
		private const decimal MaxNumber = 1000000000000;

		public int RepeatCount
		{ get { return mRepeatCount; } }

		public void DeleteHelper()
		{mHelper = null;}

		public void SetOffset(TimeSpan Time)
		{mTimeOffset = Time;}

		public TimeSpan TimeOffset
		{get {return mTimeOffset;}}

		public object Clone()
		{ return MemberwiseClone(); }

		public string Command
		{ get { return mLine; } }

		private static char[] trimarray = new char[] { '\r', '\n', ' ' };

		public string SerialData
		{
			get
			{
				if (CanCompress)
					return mLine.Trim(trimarray).Replace(" ","") + '\n';  //strip spaces
				else
					return mLine.Trim(trimarray) + '\n';  //send it "as is"
			}
		}

		private bool CanCompress
		{ get { return !IsGrblCommand; } }

		/// <summary>The number of characters that GRBL stores for this line. It leaves out comments and ignored characters.</summary>
		internal int StoredLength
		{
			get
			{
				int count = 0;
				foreach (char c in mLine)
					if (!IsIgnored(c)) count++;
				return count;
			}
		}

		/// <summary>The words up to the first mistake.</summary>
		internal IReadOnlyList<Element> Words
		{ get { return mHelper!; } }

		/// <summary>What is wrong after the last of <see cref="Words"/>, or 0.</summary>
		internal byte WordError
		{ get { return mWordError; } }

		/// <summary>
		/// The number of the error that GRBL answers, or null if it accepts the line. It depends on the lines before, so
		/// <see cref="StatePositionBuilder.AnalyzeCommand"/> sets it. A line with an error changes nothing.
		/// </summary>
		public int? Error
		{
			get { return mError == 0 ? null : mError; }
			internal set { mError = (byte)(value ?? 0); }
		}

		/// <summary>The line is only a "%". GRBL refuses it, but it means nothing and does not have to be sent.</summary>
		public bool IsProgramMarker
		{ get { return mLine.Trim() == "%"; } }

		public bool IsGrblCommand
		{ get { return mLine.StartsWith("$"); } }

		public bool IsEmpty
		{get{return mLine.Length == 0;}}

		public bool IsWriteEEPROM
		{ get { return IsGrblCommand && IsSetConf; } } //maybe need to add G10/G28.1/G30.1 ?

		// "$" at the beginning of a line, followed by numbers, by any spaces, by "=" and then averything
		private static readonly System.Text.RegularExpressions.Regex ConfRegEX = new System.Text.RegularExpressions.Regex(@"^[$](\d+)\s*=(.*)");

		private bool IsSetConf
		{ get { return ConfRegEX.IsMatch(mLine); } }

		#region G Codes

		/// <summary>The first G word. <see cref="HasG"/> knows them all.</summary>
		public Element? G
		{ get { return GetElement('G'); } }

		public bool HasG(decimal number)
		{ return HasWord('G', number); }

		public bool IsMovement
		{ get { return IsLinearMovement || IsArcMovement; } }

		public bool IsLinearMovement
		{ get { return !AxisWordsAreNoMove && (X != null || Y != null || Z != null) && (I == null && J == null && K == null && R == null); } }

		//In these commands X, Y and Z are not the end of a move whose position is known
		private bool AxisWordsAreNoMove
		{ get { return IsSetWCO || HasG(10) || HasG(28) || HasG(30) || HasG(43.1m) || HasG(49) || HasG(53); } }

		//public bool IsRapidMovement
		//{
		//	get
		//	{
		//		return (G != null && G.Number == 0);
		//	}
		//}

		public bool IsArcMovement
		{ get { return !AxisWordsAreNoMove && (I != null || J != null || K != null || R != null); } }

		public bool IsCW(bool prev)
		{
			if (HasG(2))
				return true;
			else if (HasG(3))
				return false;
			else
				return prev;
		}

		public bool IsPause
		{ get { return HasG(4); } }

		//G90

		public bool IsAbsoluteCoord
		{ get { return HasG(90); } }

		public bool IsRelativeCoord
		{ get { return HasG(91); } }

		#endregion

		#region M Codes

		/// <summary>The first M word. <see cref="HasM"/> knows them all.</summary>
		public Element? M
		{ get { return GetElement('M'); } }

		public bool HasM(decimal number)
		{ return HasWord('M', number); }

		public bool IsLaserON
		{get {return IsM3 || IsM4;}}

		public bool IsM3
		{ get { return HasM(3); } }

		public bool IsM4
		{ get { return HasM(4); } }

		public bool IsLaserOFF
		{get {return IsM5;}}

		public bool IsM5
		{ get { return HasM(5); } }

		#endregion

		#region Parameters

		public Element? T
		{ get { return GetElement('T'); } }

		public Element? S
		{ get { return GetElement('S'); } }

		public Element? P
		{ get { return GetElement('P'); } }

		public Element? X
		{ get { return GetElement('X'); } }

		public Element? Y
		{ get { return GetElement('Y'); } }

		public Element? Z
		{ get { return GetElement('Z'); } }

		public Element? I
		{ get { return GetElement('I'); } }

		public Element? J
		{ get { return GetElement('J'); } }

		public Element? K
		{ get { return GetElement('K'); } }

		public Element? L
		{ get { return GetElement('L'); } }

		public Element? F
		{ get { return GetElement('F'); } }

		public Element? R
		{ get { return GetElement('R'); } }

		#endregion

		private Element? GetElement(char key)
		{
			foreach (Element e in mHelper!)
				if (e.Command == key) return e;
			return null;
		}

		private bool HasWord(char key, decimal number)
		{
			foreach (Element e in mHelper!)
				if (e.Command == key && e.Number == number) return true;
			return false;
		}

		public override string ToString()
		{ return this.mLine; }
	}
}
