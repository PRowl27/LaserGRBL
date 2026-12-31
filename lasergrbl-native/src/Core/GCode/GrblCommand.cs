//Copyright (c) 2016-2021 Diego Settimi - https://github.com/arkypita/

// This program is free software; you can redistribute it and/or modify  it under the terms of the GPLv3 General Public License as published by  the Free Software Foundation; either version 3 of the License, or (at  your option) any later version.
// This program is distributed in the hope that it will be useful, but  WITHOUT ANY WARRANTY; without even the implied warranty of  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GPLv3  General Public License for more details.
// You should have received a copy of the GPLv3 General Public License  along with this program; if not, write to the Free Software  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307,  USA. using System;

// Modified 2026-12-30 for the LaserGRBL native port. Based on LaserGRBL/GrblCommand.cs at upstream commit 1f9337b.
// Changed: upper-casing no longer depends on the system language (defect D4). IsSetConf contains the check that upstream
// has in GrblConfST, in Core/GrblCore.cs.
// Left out: controller responses (Phase 02C), command log and preview members (Phase 05).
// The other known defects are kept on purpose. See docs/planning/phases/02b-gcode-parsing.md.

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
		private Dictionary<char, GrblCommand.Element>? mHelper;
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

			try
			{
				mHelper = new Dictionary<char, Element>();
				char cmd = '\0';
				string num = "";
				bool comment = false;
				bool oldspace = false;
				System.Text.StringBuilder sb = new System.Text.StringBuilder();

				if (!IsGrblCommand) //do not parse grbl command set
				{
					foreach (char c in mLine)
					{
						if (c == ';') //dal punto e virgola fino a fine riga -> commento!
							break;

						if (c == '(')
							comment = true;

						bool space = c == ' ' ? true : false;
						if (!comment)
						{
							if (space && !oldspace)
								sb.Append(' ');
							else if (!space)
								sb.Append(c);
						}
						oldspace = space;

						if (!comment)
						{
							if (Char.IsLetter(c))
							{
								if (cmd != '\0') //chiudi il comando precedente
									Add(new Element(cmd, Decimal.Parse(num, System.Globalization.NumberFormatInfo.InvariantInfo)));

								cmd = c; //apri il comando successivo
								num = "";
							}
							else if (Char.IsNumber(c) || c == '.' || c == '-')
							{
								num += c; //accumula il dato
							}
						}

						if (c == ')')
							comment = false;
					}

					mLine = sb.ToString();

					if (cmd != '\0')
						Add(new Element(cmd, Decimal.Parse(num, System.Globalization.NumberFormatInfo.InvariantInfo))); //aggiungi l'ultimo
				}
			}
			catch { }
		}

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

		private void Add(Element element)
		{ mHelper!.Add(element.Command, element); }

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

		public Element? G
		{ get { return GetElement('G'); } }

		public bool IsMovement
		{ get { return IsLinearMovement || IsArcMovement; } }

		public bool IsLinearMovement
		{ get { return !IsSetWCO && (X != null || Y != null || Z != null) && (I == null && J == null && R == null); } }

		//public bool IsRapidMovement
		//{
		//	get
		//	{
		//		return (G != null && G.Number == 0);
		//	}
		//}

		public bool IsArcMovement
		{ get { return !IsSetWCO && (I != null || J != null || R != null); } }

		public bool IsCW(bool prev)
		{
			if (G != null && G.Number == 2)
				return true;
			else if (G != null && G.Number == 3)
				return false;
			else
				return prev;
		}

		public bool IsPause
		{ get { return G != null && G.Number == 4; } }

		//G90

		public bool IsAbsoluteCoord
		{ get { return G != null && G.Number == 90; } }

		public bool IsRelativeCoord
		{ get { return G != null && G.Number == 91; } }

		#endregion

		#region M Codes

		public Element? M
		{ get { return GetElement('M'); } }

		public bool IsLaserON
		{get {return IsM3 || IsM4;}}

		public bool IsM3
		{ get { return M != null && M.Number == 3; } }

		public bool IsM4
		{ get { return M != null && M.Number == 4; } }

		public bool IsLaserOFF
		{get {return IsM5;}}

		public bool IsM5
		{ get { return M != null && M.Number == 5; } }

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

		public Element? F
		{ get { return GetElement('F'); } }

		public Element? R
		{ get { return GetElement('R'); } }

		#endregion

		private Element? GetElement(char key)
		{ return mHelper!.ContainsKey(key) ? mHelper[key] : null; }

		public override string ToString()
		{ return this.mLine; }
	}
}
