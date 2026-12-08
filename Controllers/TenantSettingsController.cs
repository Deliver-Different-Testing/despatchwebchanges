using DespatchWeb.Helpers;
using DespatchWeb.Interfaces;
using DespatchWeb.Models.RequestModels;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Serilog;

namespace DespatchWeb.Controllers;

/// <summary>
/// Read-only tenant-wide settings for the current tenant. These are written
/// elsewhere (e.g. a tenant admin's Dispatch settings page in the
/// Configurator, which shares the same per-tenant database) — despatchweb
/// only reads them.
/// </summary>
[Authorize]
public class TenantSettingsController(ITenantSettingsService tenantSettingsService) : Controller
{
    public async Task<IActionResult> GetDispatchAddressFormatDefault()
    {
        try
        {
            var json = await tenantSettingsService.GetDispatchAddressFormatDefaultAsync();
            return Json(json);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error getting tenant dispatch address format default: {Error}", e.Message);
            return StatusCode(500, ErrorMessageStringFormatter.Format(e));
        }
    }

    public async Task<IActionResult> GetCourierFlagLastDeliveryDefault()
    {
        try
        {
            var mode = await tenantSettingsService.GetCourierFlagLastDeliveryDefaultAsync();
            return Json(mode);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error getting tenant courier flag last delivery default: {Error}", e.Message);
            return StatusCode(500, ErrorMessageStringFormatter.Format(e));
        }
    }

    public async Task<IActionResult> GetNavStyleDefault()
    {
        try
        {
            var style = await tenantSettingsService.GetNavStyleDefaultAsync();
            return Json(style);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error getting tenant navigation style default: {Error}", e.Message);
            return StatusCode(500, ErrorMessageStringFormatter.Format(e));
        }
    }

    public async Task<IActionResult> GetPricingChangeReasonMode()
    {
        try
        {
            var mode = await tenantSettingsService.GetPricingReasonModeAsync();
            return Json(mode == PricingReasonMode.Required ? PricingReason.RequiredValue : PricingReason.OptionalValue);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error getting tenant pricing change reason mode: {Error}", e.Message);
            return StatusCode(500, ErrorMessageStringFormatter.Format(e));
        }
    }

    public async Task<IActionResult> GetAppearanceDefault()
    {
        try
        {
            var json = await tenantSettingsService.GetAppearanceDefaultAsync();
            return Json(json);
        }
        catch (Exception e)
        {
            Log.Error(e, "Error getting tenant appearance default: {Error}", e.Message);
            return StatusCode(500, ErrorMessageStringFormatter.Format(e));
        }
    }
}
