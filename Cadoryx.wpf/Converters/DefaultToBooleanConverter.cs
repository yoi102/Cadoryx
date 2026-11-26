namespace Cadoryx.wpf.Converters;

/// <summary>True for a value that is set (not null, not the default), for enabling a control by the presence of an object.</summary>
internal sealed class DefaultToBooleanConverter : DefaultConverter<bool>
{
    public static readonly DefaultToBooleanConverter NotDefaultInstance = new();

    public DefaultToBooleanConverter() : base(false, true)
    {
    }
}
