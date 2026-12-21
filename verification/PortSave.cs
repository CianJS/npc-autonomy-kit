// Serialization belongs to the host. The same game examples run under each serializer.
public static class PortSave
{
    public static T RoundTrip<T>(T state) where T : class
    {
#if UNITY_5_3_OR_NEWER
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(state);
        return Newtonsoft.Json.JsonConvert.DeserializeObject<T>(json);
#else
        var json = System.Text.Json.JsonSerializer.Serialize(state);
        return System.Text.Json.JsonSerializer.Deserialize<T>(json)!;
#endif
    }
}
