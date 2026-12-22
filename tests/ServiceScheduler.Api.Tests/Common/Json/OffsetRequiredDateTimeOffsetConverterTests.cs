using System.Text.Json;

using ServiceScheduler.Api.Common.Json;

namespace ServiceScheduler.Api.Tests.Common.Json;

public class OffsetRequiredDateTimeOffsetConverterTests
{
    private static readonly JsonSerializerOptions Options = new()
    {
        Converters = { new OffsetRequiredDateTimeOffsetConverter() },
    };

    [Theory]
    [InlineData("2027-01-12T09:00:00+01:00")]
    [InlineData("2027-01-12T08:00:00Z")]
    [InlineData("2027-01-12T09:00:00.000-06:00")]
    [InlineData("2027-01-12T08:00:00.000Z")]
    public void Accepts_times_with_offset(string text)
    {
        var value = JsonSerializer.Deserialize<DateTimeOffset>($"\"{text}\"", Options);

        Assert.Equal(DateTimeOffset.Parse(text), value);
        Assert.Equal(DateTimeOffset.Parse(text).Offset, value.Offset);
    }

    [Theory]
    [InlineData("2027-01-12T09:00:00")]
    [InlineData("2027-01-12")]
    [InlineData("12/01/2027 09:00")]
    [InlineData("2027-01-12T09:00Z")]
    public void Rejects_times_without_offset(string text)
    {
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<DateTimeOffset>($"\"{text}\"", Options));
    }

    [Fact]
    public void Writes_round_trip_format()
    {
        var json = JsonSerializer.Serialize(DateTimeOffset.Parse("2027-01-12T08:00:00Z"), Options);

        Assert.Equal("2027-01-12T08:00:00+00:00", JsonSerializer.Deserialize<string>(json));
    }
}