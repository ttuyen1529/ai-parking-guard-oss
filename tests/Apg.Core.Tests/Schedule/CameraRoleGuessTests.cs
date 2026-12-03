using Apg.Core.Schedule;

namespace Apg.Core.Tests.Schedule;

/// <summary>OB-9: đoán vai trò camera theo tên kênh trên đầu ghi.</summary>
public sealed class CameraRoleGuessTests
{
    [Theory]
    [InlineData("Bai xe", CameraRole.Parking)]
    [InlineData("BÃI XE TRƯỚC", CameraRole.Parking)]
    [InlineData("BaiXe", CameraRole.Parking)]
    [InlineData("Sân", CameraRole.Parking)]
    [InlineData("Giữ xe 2", CameraRole.Parking)]
    [InlineData("Parking-01", CameraRole.Parking)]
    [InlineData("Cổng", CameraRole.Entrance)]
    [InlineData("cua ra vao", CameraRole.Entrance)]
    [InlineData("Quầy thu ngân", CameraRole.Indoor)]
    [InlineData("Cửa hàng", CameraRole.Indoor)]
    [InlineData("Tầng 2", CameraRole.Indoor)]
    [InlineData("Kho", CameraRole.Indoor)]
    [InlineData("Cửa sau", CameraRole.Door)]
    [InlineData("Door", CameraRole.Door)]
    public void Guesses_role_from_channel_name(string name, CameraRole expected) =>
        Assert.Equal(expected, CameraRoleGuess.FromName(name));

    [Theory]
    [InlineData("Camera 01")]
    [InlineData("IPCamera 02")]
    [InlineData("D1")]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("Sandwich")] // "san" chỉ khớp nguyên từ
    public void Default_names_are_not_guessed(string? name) =>
        Assert.Null(CameraRoleGuess.FromName(name));

    [Fact]
    public void Normalize_strips_marks_and_splits_words() =>
        Assert.Equal("bai xe truoc d1", CameraRoleGuess.Normalize("Bãi-Xe  TRƯỚC_Đ1"));
}
