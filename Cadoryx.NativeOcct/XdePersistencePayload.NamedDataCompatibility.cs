using OCCT;

namespace Cadoryx.NativeOcct;

internal static partial class XdePersistencePayload
{
    internal static bool NamedDataNeedsExtension(Handle_TDataStd_NamedData data, bool xml)
    {
        using var strings = data.GetStringsContainer();
        using var reals = data.GetRealsContainer();
        using var realArrays = data.GetArraysOfRealsContainer();
        if (xml && (!strings.IsEmpty() || !reals.IsEmpty() || !realArrays.IsEmpty())) return true;
        using var integerArrays = data.GetArraysOfIntegersContainer();
        using var integerKeys = integerArrays.KeysSnapshot();
        for (int index = 1; index <= integerKeys.Length(); index++)
        {
            using var key = integerKeys.Value(index);
            using var array = integerArrays.Find(key);
            if (!StockArrayCanPersist(array, xml)) return true;
        }
        using var realKeys = realArrays.KeysSnapshot();
        for (int index = 1; index <= realKeys.Length(); index++)
        {
            using var key = realKeys.Value(index);
            using var array = realArrays.Find(key);
            if (!StockArrayCanPersist(array, xml)) return true;
        }
        return false;
    }

    private static bool StockArrayCanPersist(Handle_NCollection_HArray1_int array, bool xml) =>
        !array.IsNull() && array.Length() > 0 && !(array.Lower() == 0 && array.Upper() == 0) &&
        (!xml || array.Lower() == 1);

    private static bool StockArrayCanPersist(Handle_NCollection_HArray1_double array, bool xml) =>
        !array.IsNull() && array.Length() > 0 && !(array.Lower() == 0 && array.Upper() == 0) &&
        (!xml || array.Lower() == 1);

    internal static Handle_TDataStd_NamedData StockNamedDataCopy(Handle_TDataStd_NamedData source, bool xml)
    {
        var result = Handle_TDataStd_NamedData.Create();
        try
        {
            using var integers = source.GetIntegersContainer();
            using var reals = source.GetRealsContainer();
            using var bytes = source.GetBytesContainer();
            result.ChangeIntegers(integers);
            result.ChangeReals(reals);
            result.ChangeBytes(bytes);
            using var strings = new NCollection_DataMap_TCollection_ExtendedString_TCollection_ExtendedString();
            using var sourceStrings = source.GetStringsContainer();
            using var stringKeys = sourceStrings.KeysSnapshot();
            for (int index = 1; index <= stringKeys.Length(); index++)
            {
                using var key = stringKeys.Value(index);
                using var value = sourceStrings.Find(key);
                if (!xml || !key.ToUtf8().Contains(' ') && value.Length() > 0) strings.Bind(key, value);
            }
            result.ChangeStrings(strings);
            using var integerArrays = new NCollection_DataMap_TCollection_ExtendedString_opencascade__handle_NCollection_HArray1_int();
            using var sourceIntegers = source.GetArraysOfIntegersContainer();
            using var integerKeys = sourceIntegers.KeysSnapshot();
            for (int index = 1; index <= integerKeys.Length(); index++)
            {
                using var key = integerKeys.Value(index);
                using var array = sourceIntegers.Find(key);
                if (StockArrayCanPersist(array, xml)) integerArrays.Bind(key, array);
            }
            result.ChangeArraysOfIntegers(integerArrays);
            using var realArrays = new NCollection_DataMap_TCollection_ExtendedString_opencascade__handle_NCollection_HArray1_double();
            using var sourceReals = source.GetArraysOfRealsContainer();
            using var realKeys = sourceReals.KeysSnapshot();
            for (int index = 1; index <= realKeys.Length(); index++)
            {
                using var key = realKeys.Value(index);
                using var array = sourceReals.Find(key);
                if (StockArrayCanPersist(array, xml)) realArrays.Bind(key, array);
            }
            result.ChangeArraysOfReals(realArrays);
            return result;
        }
        catch { result.Dispose(); throw; }
    }

    internal static void RestoreNamedData(Handle_TDataStd_NamedData target, string hex)
    {
        using var decoded = DecodeNamedData(Unhex(hex));
        using var attribute = decoded.AsTDF_Attribute();
        target.Clear();
        target.Restore(attribute);
    }
}
