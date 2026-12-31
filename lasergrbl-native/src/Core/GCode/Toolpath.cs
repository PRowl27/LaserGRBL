namespace Core.GCode
{
	public enum PieceKind : byte { Travel, Burn }

	/// <summary>A straight piece of the path, in mm.</summary>
	/// <param name="Power">Relative to the highest power in the file: 1 to 255 while burning, 0 otherwise.</param>
	/// <param name="Command">The index of the command in its <see cref="GrblFile"/>.</param>
	public readonly record struct ToolpathPiece(float X1, float Y1, float X2, float Y2, byte Power, PieceKind Kind, int Command);

	/// <summary>The path of a program as straight pieces, in the order of the program, ready to be drawn.</summary>
	public class Toolpath
	{
		private const double ArcTolerance = 0.01; // mm between an arc and its pieces
		private const double MaxArcStep = Math.PI / 12;
		private const int MaxArcPieces = 1000;
		private const int CommandsPerCancelCheck = 1000;

		private readonly List<ToolpathPiece> pieces = new List<ToolpathPiece>();

		public IReadOnlyList<ToolpathPiece> Pieces => pieces;

		/// <summary>Follows the program. Commands that GRBL refuses are left out.</summary>
		public static Toolpath FromFile(GrblFile file, CancellationToken cancel = default)
		{
			Toolpath path = new Toolpath();
			GrblCommand.StatePositionBuilder state = new GrblCommand.StatePositionBuilder();
			double maxPower = file.Count > 0 ? (double)file.Range.SpindleRange.S.Max : 0;

			for (int i = 0; i < file.Count; i++)
			{
				if (i % CommandsPerCancelCheck == 0)
					cancel.ThrowIfCancellationRequested();

				GrblCommand cmd = file[i];
				float startX = (float)state.X.Number, startY = (float)state.Y.Number;
				state.AnalyzeCommand(cmd, true);
				if (cmd.Error != null)
					continue;

				PieceKind kind = state.LineBurned ? PieceKind.Burn : PieceKind.Travel;
				byte power = 0;
				if (kind == PieceKind.Burn)
					power = maxPower > 0 ? (byte)Math.Clamp((double)state.S.Number / maxPower * 255, 1, 255) : (byte)1;

				if (state.LastArcHelperResult != null)
					path.AddArc(startX, startY, (float)state.X.Number, (float)state.Y.Number, state.LastArcHelperResult, power, kind, i);
				else
					path.Add(startX, startY, (float)state.X.Number, (float)state.Y.Number, power, kind, i);
			}
			return path;
		}

		private void AddArc(float x, float y, float endX, float endY, GrblCommand.G2G3Helper arc, byte power, PieceKind kind, int command)
		{
			double step = arc.Ray > ArcTolerance ? Math.Min(MaxArcStep, 2 * Math.Acos(1 - ArcTolerance / arc.Ray)) : MaxArcStep;
			int count = (int)Math.Clamp(Math.Ceiling(Math.Abs(arc.AngularWidth) / step), 1, MaxArcPieces);

			for (int i = 1; i < count; i++)
			{
				double angle = arc.StartAngle + arc.AngularWidth * i / count;
				float nextX = (float)(arc.CenterX + arc.Ray * Math.Cos(angle)), nextY = (float)(arc.CenterY + arc.Ray * Math.Sin(angle));
				Add(x, y, nextX, nextY, power, kind, command);
				(x, y) = (nextX, nextY);
			}
			Add(x, y, endX, endY, power, kind, command);
		}

		private void Add(float x1, float y1, float x2, float y2, byte power, PieceKind kind, int command)
		{
			if (x1 != x2 || y1 != y2)
				pieces.Add(new ToolpathPiece(x1, y1, x2, y2, power, kind, command));
		}
	}
}
