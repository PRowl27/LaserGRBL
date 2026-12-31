//Copyright (c) 2016-2021 Diego Settimi - https://github.com/arkypita/

// This program is free software; you can redistribute it and/or modify  it under the terms of the GPLv3 General Public License as published by  the Free Software Foundation; either version 3 of the License, or (at  your option) any later version.
// This program is distributed in the hope that it will be useful, but  WITHOUT ANY WARRANTY; without even the implied warranty of  MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the GPLv3  General Public License for more details.
// You should have received a copy of the GPLv3 General Public License  along with this program; if not, write to the Free Software  Foundation, Inc., 59 Temple Place, Suite 330, Boston, MA 02111-1307,  USA. using System;

// Modified 2026-12-30 for the LaserGRBL native port. Based on LaserGRBL/StateBuilder.cs at upstream commit 1f9337b.
// Changed: the PWM setting and the maximum rate are parameters instead of application settings. Round14 keeps the
// rounding of .NET Framework.
// Changed 2026-12-31: the state follows GRBL 1.1h, which fixes the defects D1 to D3, D6 to D8 and D11. See
// docs/planning/phases/02c-parser-corrections.md. BBBox is replaced.
// Left out: GetCurrentAlpha, which belongs to the preview (Phase 03).

namespace Core.GCode
{
	public class JogCommand : GrblCommand
	{
		public JogCommand(string line) : base(line.Substring(3))
		{
		}
	}

	public partial class GrblCommand
	{
		public class StatePositionBuilder : StateBuilder
		{
			/// <summary>Upstream's X axis maximum rate, in mm/min, when the controller's own value is unknown.</summary>
			public const decimal DefaultMaxRateX = 4000;

			private readonly bool supportPWM;

			/// <param name="supportPWM">Upstream's "Support Hardware PWM" setting.</param>
			public StatePositionBuilder(bool supportPWM = true)
			{ this.supportPWM = supportPWM; }

			public class CumulativeElement : Element
			{
				Element mDefault;
				bool mSettled = false;
				decimal mPrevious = 0;

				public CumulativeElement(Element defval) : base(defval.Command, defval.Number)
				{mDefault = defval;}

				public bool IsDefault
				{ get { return base.Equals(mDefault); } }

				public bool IsSettled
				{ get { return mSettled; } }

				public void Update(Element? e, bool Absolute, decimal offset, decimal scale)
				{
					mPrevious = mNumber;

					if (e != null)
					{
						decimal value = Scaled(e.Number, scale);
						mNumber = Absolute ? offset + value : mNumber + value;
						mSettled = true;
					}
				}

				public decimal Previous
				{ get { return mPrevious; } }
			}

			public class LastValueElement : Element
			{
				Element mDefault;
				bool mSettled = false;

				public LastValueElement(Element defval) : base(defval.Command, defval.Number)
				{ mDefault = defval; }

				public bool IsDefault
				{ get { return base.Equals(mDefault); } }

				public bool IsSettled
				{ get { return mSettled; } }

				public void Update(Element? e, decimal scale = 1)
				{
					if (e != null)
					{
						mNumber = Scaled(e.Number, scale);
						mSettled = true;
					}
				}

				internal void Clear()
				{ mNumber = 0; }
			}

			private const decimal MillimetersPerInch = 25.4m;

			//Without the condition, X10 would become X10.0
			private static decimal Scaled(decimal value, decimal scale)
			{ return scale == 1 ? value : value * scale; }

			/// <summary>Millimeters per unit of the numbers in the program: 25.4 after G20.</summary>
			internal decimal UnitScale
			{ get { return UnitsMode.Number == 20 ? MillimetersPerInch : 1; } }

			private CumulativeElement mCurX = new CumulativeElement("X0");
			private CumulativeElement mCurY = new CumulativeElement("Y0");
			private CumulativeElement mCurZ = new CumulativeElement("Z0");

			//The offsets of G92
			private decimal mG92X = 0;
			private decimal mG92Y = 0;
			private decimal mG92Z = 0;

			//The offsets that G10 L20 has given to the coordinate system
			private decimal mSystemX = 0;
			private decimal mSystemY = 0;
			private decimal mSystemZ = 0;

			//G43.1
			private decimal mToolLength = 0;

			private LastValueElement mCurF = new LastValueElement("F0");
			private LastValueElement mCurS = new LastValueElement("S0");

			public G2G3Helper? LastArcHelperResult;

			/// <param name="maxRateX">The controller's X axis maximum rate, in mm/min. Used for G0 and to cap the feed rate.</param>
			public TimeSpan AnalyzeCommand(GrblCommand cmd, bool compute, decimal maxRateX = DefaultMaxRateX)
			{
				bool delete = !cmd.JustBuilt;
				if (!cmd.JustBuilt) cmd.BuildHelper();

				LastArcHelperResult = null;
				LineBurned = false;

				TimeSpan rv = TimeSpan.Zero;
				if (cmd is not JogCommand)
					cmd.Error = GrblCheck.Check(cmd, this);

				if (cmd.Error == null)
				{
					bool feedPerMinute = FeedPerMinute;
					UpdateModalsNB(cmd);
					UpdateWCO(cmd);
					UpdateXYZ(cmd);
					if (cmd.HasG(92.1m) && cmd is not JogCommand) //after the move: axis words on this line still use the old offsets
						mG92X = mG92Y = mG92Z = 0;
					UpdateFS(cmd, feedPerMinute);
					LineBurned = LaserBurning;

					if (compute) rv = ComputeExecutionTime(cmd, maxRateX);
					if (cmd is not JogCommand && (cmd.HasM(2) || cmd.HasM(30))) EndProgram();
				}
				if (delete) cmd.DeleteHelper();

				return rv;
			}

			/// <summary>The laser was on during the last line. It can be off afterwards, if the line also ended the program.</summary>
			public bool LineBurned { get; private set; }

			/// <summary>
			/// The program has used positions that only the controller knows, such as G28 or G55. From there on the position can
			/// be wrong.
			/// </summary>
			public bool PositionIsUncertain { get; private set; }

			internal bool FeedPerMinute
			{ get { return FeedRateMode.Number == 94; } }

			internal int Plane
			{ get { return (int)PlaneSelect.Number; } }

			internal int CoordinateSystem
			{ get { return (int)CoordinateSelect.Number; } }

			private void UpdateFS(GrblCommand cmd, bool feedPerMinute)
			{
				if (cmd is JogCommand || !cmd.Words.Any()) //GRBL doesn't execute an empty line
					return;

				//G93 needs its own F on every line, and changing the mode clears the last one. As GRBL does, F is converted only
				//if the mode was G94 before.
				if (cmd.F == null && !(feedPerMinute && FeedPerMinute))
					mCurF.Clear();
				mCurF.Update(cmd.F, feedPerMinute && FeedPerMinute ? UnitScale : 1);
				mCurS.Update(cmd.S);
			}

			private void UpdateXYZ(GrblCommand cmd)
			{
				if (cmd is JogCommand)
				{
					decimal scale = cmd.HasG(20) ? MillimetersPerInch : cmd.HasG(21) ? 1 : UnitScale;
					Move(cmd, cmd.IsAbsoluteCoord, scale);
				}
				else if (DependsOnTheController(cmd))
				{
					PositionIsUncertain = true;
					if (IsProbe && cmd.IsMovement) //it can stop anywhere before its target
						return;
				}

				if (cmd is not JogCommand && cmd.IsMovement)
					Move(cmd, ABS, UnitScale);
			}

			private void Move(GrblCommand cmd, bool absolute, decimal scale)
			{
				mCurX.Update(cmd.X, absolute, WcoX, scale);
				mCurY.Update(cmd.Y, absolute, WcoY, scale);
				mCurZ.Update(cmd.Z, absolute, WcoZ, scale);
			}

			private bool DependsOnTheController(GrblCommand cmd)
			{
				if (IsProbe && cmd.IsMovement)
					return true;
				if (cmd.IsArcMovement && Plane != 17) //the end is known, but not the area
					return true;
				if (cmd.HasG(10) && (cmd.L?.Number is not (>= 20 and < 21) || !IsActiveSystem(cmd.P)))
					return true;
				return cmd.HasG(28) || cmd.HasG(30) || (cmd.HasG(53) && (cmd.X != null || cmd.Y != null || cmd.Z != null)) || CoordinateSystem != 54;
			}

			private bool IsProbe
			{ get { return MotionMode.Number > 38 && MotionMode.Number < 39; } }

			private bool IsActiveSystem(Element? p)
			{
				int system = p == null ? 0 : (int)p.Number;
				return system == 0 || system + 53 == CoordinateSystem;
			}

			private void UpdateWCO(GrblCommand cmd)
			{
				if (cmd is JogCommand)
					return;

				if (cmd.HasG(43.1m) && cmd.Z != null)
					mToolLength = Scaled(cmd.Z.Number, UnitScale);
				else if (cmd.HasG(49))
					mToolLength = 0;

				if (cmd.IsSetWCO)
				{
					if (cmd.X != null) mG92X = mCurX.Number - mSystemX - Scaled(cmd.X.Number, UnitScale);
					if (cmd.Y != null) mG92Y = mCurY.Number - mSystemY - Scaled(cmd.Y.Number, UnitScale);
					if (cmd.Z != null) mG92Z = mCurZ.Number - mSystemZ - mToolLength - Scaled(cmd.Z.Number, UnitScale);
				}
				else if (cmd.HasG(10) && !DependsOnTheController(cmd))
				{
					if (cmd.X != null) mSystemX = mCurX.Number - mG92X - Scaled(cmd.X.Number, UnitScale);
					if (cmd.Y != null) mSystemY = mCurY.Number - mG92Y - Scaled(cmd.Y.Number, UnitScale);
					if (cmd.Z != null) mSystemZ = mCurZ.Number - mG92Z - mToolLength - Scaled(cmd.Z.Number, UnitScale);
				}
			}

			public bool HasWCO
			{ get { return WcoX != 0 || WcoY != 0 || WcoZ != 0; } }

			public decimal WcoX
			{ get { return mSystemX + mG92X; } }

			public decimal WcoY
			{ get { return mSystemY + mG92Y; } }

			public decimal WcoZ
			{ get { return mSystemZ + mG92Z + mToolLength; } }

			public LastValueElement F
			{ get { return mCurF; } }

			public LastValueElement S
			{ get { return mCurS; } }

			public CumulativeElement X
			{ get { return mCurX; } }

			public CumulativeElement Y
			{ get { return mCurY; } }

			public CumulativeElement Z
			{ get { return mCurZ; } }

			public bool TrueMovement()
			{ return (mCurX.Number != mCurX.Previous || mCurY.Number != mCurY.Previous || G2G3); }

			private TimeSpan ComputeExecutionTime(GrblCommand cmd, decimal maxRateX)
			{
				decimal f = cmd is JogCommand && cmd.F != null ? cmd.F.Number : mCurF.Number;

				if (!FeedPerMinute && G1G2G3 && cmd.IsMovement && cmd is not JogCommand) //G93: F is 1 / minutes
				{
					if (IsXYArc(cmd)) GetArcHelper(cmd);
					return f == 0 ? TimeSpan.Zero : Seconds(60 / (double)f);
				}

				if (G0 && cmd.IsLinearMovement)
					return Seconds(60 * (double)GetSegmentLenght(cmd) / (double)maxRateX); //todo: use a better computation of xy if different x/y max speed
				else if (G1G2G3 && cmd.IsMovement && f != 0)
					return Seconds(60 * (double)GetSegmentLenght(cmd) / (double)Math.Min(f, maxRateX));
				else if (cmd.IsPause)
					return Seconds((double)(cmd.P?.Number ?? cmd.S?.Number ?? 0));
				else
					return TimeSpan.Zero;
			}

			//A line can take longer than a TimeSpan can hold, for example with a very small F
			private static TimeSpan Seconds(double value)
			{ return value < TimeSpan.MaxValue.TotalSeconds ? TimeSpan.FromSeconds(value) : TimeSpan.MaxValue; }

			private decimal GetSegmentLenght(GrblCommand cmd)
			{
				if (IsXYArc(cmd))
					return (decimal)GetArcHelper(cmd).AbsLenght;
				else if (cmd.IsMovement)
					return MathHelper.LinearDistance(mCurX.Previous, mCurY.Previous, mCurX.Number, mCurY.Number);
				else
					return 0;
			}

			private bool IsXYArc(GrblCommand cmd)
			{ return cmd.IsArcMovement && Plane == 17; }

			public bool G2
			{ get { return MotionMode.Number == 2; } }

			public bool G2G3
			{ get { return MotionMode.Number == 2 || MotionMode.Number == 3; } }

			public bool G0G1
			{ get { return MotionMode.Number == 0 || MotionMode.Number == 1; } }

			public bool G0
			{ get { return MotionMode.Number == 0; } }

			public bool G1G2G3
			{ get { return MotionMode.Number == 1 || MotionMode.Number == 2 || MotionMode.Number == 3; } }

			public bool ABS
			{ get { return DistanceMode.Number == 90; } }

			public bool M3M4
			{ get { return SpindleState.Number == 3 || SpindleState.Number == 4; } }

			public bool LaserBurning
			{ get { return (!supportPWM || S.Number > 0) && (SpindleState.Number == 3 || (SpindleState.Number == 4 && MotionMode.Number != 0)); } }

			public void Homing()
			{
				mCurX = new CumulativeElement("X0");
				mCurY = new CumulativeElement("Y0");
				mCurZ = new CumulativeElement("Z0");
			}

			public G2G3Helper GetArcHelper(GrblCommand cmd)
			{
				LastArcHelperResult = new G2G3Helper(this, cmd);
				return LastArcHelperResult;
			}
		}

		public class StateBuilder
		{
			//This class is able to parse a series of gcode lines and build the parser state
			//https://github.com/gnea/grbl/wiki/Grbl-v1.1-Commands#g---view-gcode-parser-state

			/*
			Motion Mode					[G0], G1, G2, G3, G38.2, G38.3, G38.4, G38.5, G80
			Coordinate System Select	[G54], G55, G56, G57, G58, G59
			Plane Select				[G17], G18, G19
			Distance Mode				[G90], G91
			Arc IJK Distance Mode		[G91.1]
			Feed Rate Mode				G93, [G94]
			Units Mode					G20, [G21]
			Cutter Radius Compensation	[G40]
			Tool Length Offset			G43.1, [G49]
			Program Mode				[M0], M1, M2, M30
			Spindle State				M3, M4, [M5]
			Coolant State				M7, M8, [M9]
			*/

			public class ModalElement : Element
			{
				List<Element> mOptions = new List<Element>();
				Element mDefault;
				bool mSettled = false;


				public ModalElement(Element defval, params Element[] options) : base(defval.Command, defval.Number)
				{
					mDefault = defval;
					mOptions.Add(defval);
					foreach (Element e in options)
						mOptions.Add(e);
				}

				public bool IsDefault
				{ get { return base.Equals(mDefault); } }

				public bool IsSettled
				{ get { return mSettled; } }

				public void Update(Element? e)
				{
					if (e != null && mOptions.Contains(e))
					{
						mCommand = e.Command;
						mNumber = e.Number;
						mSettled = true;
					}
				}
			}

			public ModalElement MotionMode = new ModalElement("G0", "G1", "G2", "G3", "G38.2", "G38.3", "G38.4", "G38.5", "G80");
			protected ModalElement CoordinateSelect = new ModalElement("G54", "G55", "G56", "G57", "G58", "G59");
			protected ModalElement PlaneSelect = new ModalElement("G17", "G18", "G19");
			protected ModalElement DistanceMode = new ModalElement("G90", "G91");
			protected ModalElement ArcDistanceMode = new ModalElement("G91.1");
			protected ModalElement FeedRateMode = new ModalElement("G94", "G93");
			protected ModalElement UnitsMode = new ModalElement("G21", "G20");
			protected ModalElement CutterRadiusCompensation = new ModalElement("G40");
			protected ModalElement ToolLengthOffset = new ModalElement("G49", "G43.1");
			protected ModalElement ProgramMode = new ModalElement("M0", "M1", "M2", "M30");
			protected ModalElement CoolantState = new ModalElement("M9", "M7", "M8");
			protected ModalElement SpindleState = new ModalElement("M5", "M3", "M4");

			//private void UpdateModals(GrblCommand cmd) //update modals - BUILD IF NEEDED
			//{
			//	bool delete = !cmd.JustBuilt;
			//	if (!cmd.JustBuilt) cmd.BuildHelper();

			//	UpdateModalsNB(cmd);

			//	if (delete) cmd.DeleteHelper();
			//}

			protected void UpdateModalsNB(GrblCommand cmd) //update modals - EXTERNAL BUILD
			{
				if (cmd is JogCommand)
					return;

				foreach (Element word in cmd.Words)
				{
					if (word.Command == 'G')
					{
						MotionMode.Update(word);
						CoordinateSelect.Update(word);
						PlaneSelect.Update(word);
						DistanceMode.Update(word);
						ArcDistanceMode.Update(word);
						FeedRateMode.Update(word);
						UnitsMode.Update(word);
						CutterRadiusCompensation.Update(word);
						ToolLengthOffset.Update(word);
					}
					else if (word.Command == 'M')
					{
						ProgramMode.Update(word);
						CoolantState.Update(word);
						SpindleState.Update(word);
					}
				}
			}

			//M2 and M30 reset these modes, but not the units, the feed rate and the power (gcode.c, "program complete")
			protected void EndProgram()
			{
				MotionMode.Update("G1");
				PlaneSelect.Update("G17");
				DistanceMode.Update("G90");
				FeedRateMode.Update("G94");
				CoordinateSelect.Update("G54");
				SpindleState.Update("M5");
				CoolantState.Update("M9");
			}

			public IEnumerable<Element> GetSettledModals()
			{
				List<Element> rv = new List<Element>();

				AddSettled(rv, CoordinateSelect);
				AddSettled(rv, PlaneSelect);
				AddSettled(rv, DistanceMode);
				AddSettled(rv, ArcDistanceMode);
				AddSettled(rv, FeedRateMode);
				AddSettled(rv, UnitsMode);
				AddSettled(rv, CutterRadiusCompensation);
				AddSettled(rv, ToolLengthOffset);
				AddSettled(rv, ProgramMode);
				AddSettled(rv, CoolantState);
				AddSettled(rv, SpindleState);

				return rv;
			}

			private void AddSettled(List<Element> list, ModalElement element)
			{if (element.IsSettled) list.Add(element);}

		}

		public bool IsSetWCO
		{ get { return HasG(92); } }

		public class G2G3Helper
		{
			public double CenterX;
			public double CenterY;
			public double Lenght => AngularWidth * Ray;
			public double AbsLenght => Math.Abs(Lenght);
			public bool CW;

			public double Ray;

			public double RectX;
			public double RectY;
			public double RectW;
			public double RectH;

			/// <summary>Stands in for System.Windows.Rect, which .NET provides only on Windows.</summary>
			public readonly record struct Rect(double X, double Y, double Width, double Height);

			public Rect BBox;

			public double StartAngle;
			public double EndAngle;
			public double AngularWidth;

			public G2G3Helper(GrblCommand.StatePositionBuilder spb, GrblCommand cmd)
			{
				bool jb = cmd.JustBuilt;
				if (!jb) cmd.BuildHelper();

				CW = spb.G2;

				double aX = (double)spb.X.Previous; //startX
				double aY = (double)spb.Y.Previous; //startY
				double bX = (double)spb.X.Number;	//endX
				double bY = (double)spb.Y.Number;   //endY
				double oX = 0.0;
				double oY = 0.0;
				if (cmd.R != null) //G2G3 use R cmd
				{
					(oX, oY) = CenterFromRadius(bX - aX, bY - aY, (double)(cmd.R.Number * spb.UnitScale), CW);
				}
				else
				{
					oX = cmd.I != null ? (double)(cmd.I.Number * spb.UnitScale) : 0.0; //offsetX
					oY = cmd.J != null ? (double)(cmd.J.Number * spb.UnitScale) : 0.0; //offsetY
				}

				CenterX = aX + oX; //centerX
				CenterY = aY + oY; //centerY

				Ray = Math.Sqrt(oX * oX + oY * oY);  //raggio

				RectX = CenterX - Ray;
				RectY = CenterY - Ray;
				RectW = 2 * Ray;
				RectH = 2 * Ray;

				StartAngle = CalculateAngle(CenterX, CenterY, aX, aY); //angolo iniziale
				EndAngle = CalculateAngle(CenterX, CenterY, bX, bY); //angolo finale
				AngularWidth = AngularDistance(StartAngle, EndAngle, spb.G2);

				if (Circle(aX, aY, bX, bY))
					BBox = new Rect(RectX, RectY, RectW, RectH);
				else
					BBox = Bounds();

				if (!jb) cmd.DeleteHelper();
			}

			//As GRBL calculates it (gcode.c, "arc radius mode"). A negative radius asks for the longer of the two arcs
			private static (double X, double Y) CenterFromRadius(double x, double y, double r, bool cw)
			{
				if (x == 0 && y == 0) //only the third axis moves. GRBL divides by zero here
					return (0, 0);

				double h = 4 * r * r - x * x - y * y;
				h = -Math.Sqrt(Math.Max(0, h)) / Math.Sqrt(x * x + y * y);
				if (!cw) h = -h;
				if (r < 0) h = -h;
				return (0.5 * (x - y * h), 0.5 * (y + x * h));
			}

			private bool Circle(double aX, double aY, double bX, double bY)
			{
				return aX == bX && aY == bY;
			}

			private static double CalculateAngle(double x1, double y1, double x2, double y2)
			{
				// returns Angle of line between 2 points and X axis (according to quadrants)
				double Angle = 0;

				if (x1 == x2 && y1 == y2) // same points
					return 0;
				else if (x1 == x2) // 90 or 270
				{
					Angle = Math.PI / 2;
					if (y1 > y2) Angle += Math.PI;
				}
				else if (y1 == y2) // 0 or 180
				{
					Angle = 0;
					if (x1 > x2) Angle += Math.PI;
				}
				else
				{
					Angle = Math.Atan(Math.Abs((y2 - y1) / (x2 - x1))); // 1. quadrant
					if (x1 > x2 && y1 < y2) // 2. quadrant
						Angle = Math.PI - Angle;
					else if (x1 > x2 && y1 > y2) // 3. quadrant
						Angle += Math.PI;
					else if (x1 < x2 && y1 > y2) // 4. quadrant
						Angle = 2 * Math.PI - Angle;
				}
				return Angle;
			}

			private static double AngularDistance(double aA, double bA, bool cw)
			{
				if (cw)
					return bA >= aA ? (bA - 2 * Math.PI - aA) : bA - aA;
				else
					return -(aA >= bA ? (aA - 2 * Math.PI - bA) : aA - bA);
			}

			/// <summary>
			/// Math.Round(value, 14) as .NET Framework does it. .NET 11 rounds more exactly, but then an arc that starts at X0
			/// can end up with a minimum of -7E-15 where the original has 0, and so with another quadrant.
			/// </summary>
			private static double Round14(double value)
			{ return Math.Round(value * 1E14) / 1E14; }

			//The two ends of the arc, and each of the outermost points of its circle that lies between them
			private Rect Bounds()
			{
				double startX = Round14(Ray * Math.Cos(StartAngle)), startY = Round14(Ray * Math.Sin(StartAngle));
				double endX = Round14(Ray * Math.Cos(EndAngle)), endY = Round14(Ray * Math.Sin(EndAngle));

				double minX = Passes(2) ? -Ray : Math.Min(startX, endX);
				double maxX = Passes(0) ? Ray : Math.Max(startX, endX);
				double minY = Passes(3) ? -Ray : Math.Min(startY, endY);
				double maxY = Passes(1) ? Ray : Math.Max(startY, endY);

				return new Rect(minX + CenterX, minY + CenterY, maxX - minX, maxY - minY);
			}

			//Does the arc pass the point at 0, 90, 180 or 270 degrees? An arc that ends there up to rounding counts, which makes
			//no difference, because its end is that point then
			private bool Passes(int quarter)
			{
				const double tolerance = 1E-9;
				double fromStart = quarter * Math.PI / 2 - StartAngle;
				if (CW) fromStart = -fromStart;
				if (fromStart < -tolerance) fromStart += 2 * Math.PI;
				return fromStart <= Math.Abs(AngularWidth) + tolerance;
			}
		}
	}
}
