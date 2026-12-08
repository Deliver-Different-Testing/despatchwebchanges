using DespatchWeb.Controllers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.RequestModels;
using JetBrains.Annotations;
using Microsoft.AspNetCore.Mvc;
using NSubstitute;

namespace DespatchWeb.Tests.Controllers;

[TestSubject(typeof(TenantSettingsController))]
public class TenantSettingsControllerTests
{
    private readonly ITenantSettingsService _tenantSettingsServiceMock = Substitute.For<ITenantSettingsService>();

    private TenantSettingsController CreateController() => new(_tenantSettingsServiceMock);

    [Fact]
    public async Task GetDispatchAddressFormatDefault_ReturnsTheStoredJson()
    {
        _tenantSettingsServiceMock.GetDispatchAddressFormatDefaultAsync()
            .Returns("{\"fields\":[\"streetNumber\"]}");
        var controller = CreateController();

        var result = await controller.GetDispatchAddressFormatDefault();

        var json = Assert.IsType<JsonResult>(result);
        Assert.Equal("{\"fields\":[\"streetNumber\"]}", json.Value);
    }

    [Fact]
    public async Task GetDispatchAddressFormatDefault_WhenNotConfigured_ReturnsNull()
    {
        _tenantSettingsServiceMock.GetDispatchAddressFormatDefaultAsync().Returns((string)null!);
        var controller = CreateController();

        var result = await controller.GetDispatchAddressFormatDefault();

        var json = Assert.IsType<JsonResult>(result);
        Assert.Null(json.Value);
    }

    [Fact]
    public async Task GetCourierFlagLastDeliveryDefault_ReturnsTheStoredMode()
    {
        _tenantSettingsServiceMock.GetCourierFlagLastDeliveryDefaultAsync().Returns("region");
        var controller = CreateController();

        var result = await controller.GetCourierFlagLastDeliveryDefault();

        var json = Assert.IsType<JsonResult>(result);
        Assert.Equal("region", json.Value);
    }

    [Fact]
    public async Task GetNavStyleDefault_ReturnsTheStoredStyle()
    {
        _tenantSettingsServiceMock.GetNavStyleDefaultAsync().Returns("dfrnt");
        var controller = CreateController();

        var result = await controller.GetNavStyleDefault();

        var json = Assert.IsType<JsonResult>(result);
        Assert.Equal("dfrnt", json.Value);
    }

    [Fact]
    public async Task GetNavStyleDefault_WhenTheReadFails_Returns500()
    {
        _tenantSettingsServiceMock.GetNavStyleDefaultAsync()
            .Returns(Task.FromException<string?>(new InvalidOperationException("Invalid column name")));
        var controller = CreateController();

        var result = await controller.GetNavStyleDefault();

        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Theory]
    [InlineData(PricingReasonMode.Required, "required")]
    [InlineData(PricingReasonMode.Optional, "optional")]
    public async Task GetPricingChangeReasonMode_ReturnsTheResolvedMode(PricingReasonMode mode, string expected)
    {
        _tenantSettingsServiceMock.GetPricingReasonModeAsync().Returns(mode);

        var result = await CreateController().GetPricingChangeReasonMode();

        Assert.Equal(expected, Assert.IsType<JsonResult>(result).Value);
    }

    [Fact]
    public async Task GetPricingChangeReasonMode_WhenTheReadFails_Returns500()
    {
        _tenantSettingsServiceMock.GetPricingReasonModeAsync()
            .Returns(Task.FromException<PricingReasonMode>(new InvalidOperationException("Invalid column name")));

        var result = await CreateController().GetPricingChangeReasonMode();

        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
    }

    [Fact]
    public async Task GetAppearanceDefault_ReturnsTheStoredJson()
    {
        _tenantSettingsServiceMock.GetAppearanceDefaultAsync().Returns("{\"contrast\":\"high\"}");
        var controller = CreateController();

        var result = await controller.GetAppearanceDefault();

        var json = Assert.IsType<JsonResult>(result);
        Assert.Equal("{\"contrast\":\"high\"}", json.Value);
    }

    [Fact]
    public async Task GetAppearanceDefault_WhenTheReadFails_Returns500()
    {
        _tenantSettingsServiceMock.GetAppearanceDefaultAsync()
            .Returns(Task.FromException<string?>(new InvalidOperationException("Invalid column name")));
        var controller = CreateController();

        var result = await controller.GetAppearanceDefault();

        Assert.Equal(500, Assert.IsType<ObjectResult>(result).StatusCode);
    }
}
