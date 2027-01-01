namespace RDCore.HexIDE;

/// <summary>
/// The icons of the add-in's bars, as SVG path data in a box of 16 by 16. Undo, Redo, Run and Stop are Undo 16 filled, Redo 16 filled,
/// Play 16 filled and Stop 16 filled of the Fluent UI System Icons (MIT, NOTICE.md), as HexIDE's own buttons have them; the others are
/// RDCore's own.
/// </summary>
internal static class BarIcons
{
    /// <summary>
    /// A plus.
    /// </summary>
    public const string NewForm = "M7.25 2.75C7.25 2.33579 7.58579 2 8 2C8.41421 2 8.75 2.33579 8.75 2.75V7.25H13.25C13.6642 7.25 14 7.58579 14 8C14 8.41421 13.6642 8.75 13.25 8.75H8.75V13.25C8.75 13.6642 8.41421 14 8 14C7.58579 14 7.25 13.6642 7.25 13.25V8.75H2.75C2.33579 8.75 2 8.41421 2 8C2 7.58579 2.33579 7.25 2.75 7.25H7.25Z";

    /// <summary>
    /// An arrow that turns back.
    /// </summary>
    public const string Undo = "M3 2.75C3 2.33579 3.33579 2 3.75 2C4.16421 2 4.5 2.33579 4.5 2.75V5.84461L7.17304 3.17157C8.73513 1.60948 11.2678 1.60948 12.8299 3.17157C14.392 4.73367 14.392 7.26633 12.8299 8.82843L7.87994 13.7784C7.58705 14.0713 7.11217 14.0713 6.81928 13.7784C6.52639 13.4855 6.52639 13.0106 6.81928 12.7177L11.7692 7.76777C12.7455 6.79146 12.7455 5.20854 11.7692 4.23223C10.7929 3.25592 9.21001 3.25592 8.2337 4.23223L5.96593 6.5H8.25C8.66421 6.5 9 6.83579 9 7.25C9 7.66421 8.66421 8 8.25 8H3.85C3.38056 8 3 7.61944 3 7.15V2.75Z";

    /// <summary>
    /// An arrow that turns forward.
    /// </summary>
    public const string Redo = "M13.0015 2.75C13.0015 2.33579 12.6657 2 12.2515 2C11.8372 2 11.5015 2.33579 11.5015 2.75V5.84461L8.82843 3.17157C7.26633 1.60948 4.73367 1.60948 3.17157 3.17157C1.60948 4.73367 1.60948 7.26633 3.17157 8.82843L8.12152 13.7784C8.41442 14.0713 8.88929 14.0713 9.18218 13.7784C9.47508 13.4855 9.47508 13.0106 9.18218 12.7177L4.23223 7.76777C3.25592 6.79146 3.25592 5.20854 4.23223 4.23223C5.20854 3.25592 6.79146 3.25592 7.76777 4.23223L10.0355 6.5H7.75146C7.33725 6.5 7.00146 6.83579 7.00146 7.25C7.00146 7.66421 7.33725 8 7.75146 8H12.1515C12.6209 8 13.0015 7.61944 13.0015 7.15V2.75Z";

    /// <summary>
    /// A cross.
    /// </summary>
    public const string Delete = "M3.22 3.22C3.51 2.93 3.99 2.93 4.28 3.22L8 6.94L11.72 3.22C12.01 2.93 12.49 2.93 12.78 3.22C13.07 3.51 13.07 3.99 12.78 4.28L9.06 8L12.78 11.72C13.07 12.01 13.07 12.49 12.78 12.78C12.49 13.07 12.01 13.07 11.72 12.78L8 9.06L4.28 12.78C3.99 13.07 3.51 13.07 3.22 12.78C2.93 12.49 2.93 12.01 3.22 11.72L6.94 8L3.22 4.28C2.93 3.99 2.93 3.51 3.22 3.22Z";

    /// <summary>
    /// An arrow up: move up.
    /// </summary>
    public const string MoveUp = "M8 1.5L13.2 6.7L12.1 7.8L8.75 4.45V14.5H7.25V4.45L3.9 7.8L2.8 6.7Z";

    /// <summary>
    /// An arrow down: move down.
    /// </summary>
    public const string MoveDown = "M8 14.5L2.8 9.3L3.9 8.2L7.25 11.55V1.5H8.75V11.55L12.1 8.2L13.2 9.3Z";

    /// <summary>
    /// The arrows of the Tab key.
    /// </summary>
    public const string TabOrder = "M1 3.75H8.6L7.2 2.35L8.2 1.35L11.35 4.5L8.2 7.65L7.2 6.65L8.6 5.25H1ZM12.5 1.5H14V7.5H12.5ZM15 10.75H7.4L8.8 9.35L7.8 8.35L4.65 11.5L7.8 14.65L8.8 13.65L7.4 12.25H15ZM2 8.5H3.5V14.5H2Z";

    /// <summary>
    /// A magnet.
    /// </summary>
    public const string SnapToGrid = "M2 1.5H6V8.5A2 2 0 0 0 10 8.5V1.5H14V8.5A6 6 0 0 1 2 8.5ZM3.3 2.8V4.6H4.7V2.8ZM11.3 2.8V4.6H12.7V2.8Z";

    /// <summary>
    /// Nine dots.
    /// </summary>
    public const string ShowGrid = "M1.4 1.4h2.2v2.2h-2.2ZM6.9 1.4h2.2v2.2h-2.2ZM12.4 1.4h2.2v2.2h-2.2ZM1.4 6.9h2.2v2.2h-2.2ZM6.9 6.9h2.2v2.2h-2.2ZM12.4 6.9h2.2v2.2h-2.2ZM1.4 12.4h2.2v2.2h-2.2ZM6.9 12.4h2.2v2.2h-2.2ZM12.4 12.4h2.2v2.2h-2.2Z";

    /// <summary>
    /// A triangle that points right: Run all.
    /// </summary>
    public const string Run = "M6.23541 2.1919C5.2355 1.62944 4 2.352 4 3.49925V12.4995C4 13.6468 5.23546 14.3693 6.23537 13.8069L14.2356 9.30692C15.2551 8.73348 15.2551 7.26566 14.2357 6.69219L6.23541 2.1919Z";

    /// <summary>
    /// A triangle and a cross: run what failed.
    /// </summary>
    public const string RunFailed = "M1.5 1.5L11 7L1.5 12.5ZM10.1 9L12.25 11.15L14.4 9L15.5 10.1L13.35 12.25L15.5 14.4L14.4 15.5L12.25 13.35L10.1 15.5L9 14.4L11.15 12.25L9 10.1Z";

    /// <summary>
    /// A triangle beside three lines: run what is selected.
    /// </summary>
    public const string RunSelected = "M1 3L8 8L1 13ZM9.5 3H15V4.5H9.5ZM10 7.25H15V8.75H10ZM9.5 11.5H15V13H9.5Z";

    /// <summary>
    /// An arrow that goes round.
    /// </summary>
    public const string Refresh = "M14 8A6 6 0 1 1 11.6 3.2L10.7 4.4A4.5 4.5 0 1 0 12.5 8ZM14 1.5V6.5H9Z";

    /// <summary>
    /// A square: stop what runs.
    /// </summary>
    public const string Stop = "M3.5 2C2.67157 2 2 2.67157 2 3.5V12.5C2 13.3284 2.67157 14 3.5 14H12.5C13.3284 14 14 13.3284 14 12.5V3.5C14 2.67157 13.3284 2 12.5 2H3.5Z";
}
