#if NETSTANDARD2_1
namespace System.Runtime.CompilerServices
{
    internal static class IsExternalInit { }
}

// The DLL is compiled with the kit SDK. Engines only need the .NET Standard 2.1 runtime.
namespace System
{
    internal static class PortableGuards
    {
        extension(ArgumentNullException)
        {
            public static void ThrowIfNull(object? value)
            {
                if (value is null) throw new ArgumentNullException(nameof(value));
            }
        }

        extension(ArgumentException)
        {
            public static void ThrowIfNullOrWhiteSpace(string? value)
            {
                ArgumentNullException.ThrowIfNull(value);
                if (string.IsNullOrWhiteSpace(value)) throw new ArgumentException("Expected an identifier.");
            }
        }

        extension(ArgumentOutOfRangeException)
        {
            public static void ThrowIfLessThan(long value, long minimum)
            {
                if (value < minimum) throw new ArgumentOutOfRangeException(nameof(value));
            }

            public static void ThrowIfNegative(long value) => ArgumentOutOfRangeException.ThrowIfLessThan(value, 0);
            public static void ThrowIfNegativeOrZero(long value) => ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
        }

        extension(Enum)
        {
            public static bool IsDefined<T>(T value) where T : struct, Enum => Enum.IsDefined(typeof(T), value);
        }
    }
}
#endif
