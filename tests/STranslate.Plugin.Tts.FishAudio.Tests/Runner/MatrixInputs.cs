using System.Reflection;

// Only factories implementing this contract describe their arguments. Do not
// traverse arbitrary delegate targets or serialize diagnostic context.
internal sealed record MatrixInputs(string Locale, bool Dark, double Dpi);

internal interface IMatrixRegistration
{
    Task RunAsync();
    MatrixInputs Inputs { get; }
    MethodInfo Body { get; }
    IEnumerable<(double Width, MethodInfo? Check)> Steps { get; }
}
