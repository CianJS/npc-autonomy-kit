using Npc.Autonomy;

// Serialization belongs to the host. The same game examples run under each serializer.
public static class PortSave
{
    public static AgentSnapshot RoundTrip(AgentSnapshot state)
    {
#if UNITY_5_3_OR_NEWER
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(state);
        return Newtonsoft.Json.JsonConvert.DeserializeObject<AgentSnapshot>(json);
#else
        var json = System.Text.Json.JsonSerializer.Serialize(state);
        return System.Text.Json.JsonSerializer.Deserialize<AgentSnapshot>(json)!;
#endif
    }
}
