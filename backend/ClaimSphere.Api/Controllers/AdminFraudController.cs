using ClaimSphere.Api.Data;
using ClaimSphere.Api.Models;
using ClaimSphere.Api.Services.Fraud;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace ClaimSphere.Api.Controllers;

// The admin's view of fraud detection: how much each check has to work with, and the learned
// model's state. Retrain on demand.
[ApiController]
[Route("api/admin/fraud")]
[Authorize(Roles = "Admin")]
public class AdminFraudController : ControllerBase
{
    private readonly ApplicationDbContext _context;
    private readonly FraudModel _model;

    public AdminFraudController(ApplicationDbContext context, FraudModel model)
    {
        _context = context;
        _model = model;
    }

    [HttpGet]
    public async Task<IActionResult> Get(CancellationToken cancellationToken) => Ok(await StatusAsync(await _model.StatusAsync(cancellationToken), cancellationToken));

    [HttpPost("retrain")]
    public async Task<IActionResult> Retrain(CancellationToken cancellationToken) => Ok(await StatusAsync(await _model.TrainAsync(cancellationToken), cancellationToken));

    private async Task<object> StatusAsync(FraudModel.Status model, CancellationToken cancellationToken) => new
    {
        ClaimsCompared = await _context.Claims.CountAsync(cancellationToken),
        AnomalyMinimum = AnomalyCheck.MinimumClaims,
        PhotosFingerprinted = await _context.ClaimDocuments.CountAsync(d => d.DocumentType == ClaimDocumentType.DamagePhoto
            && d.PerceptualHash != null && d.PerceptualHash.StartsWith("p1:") && d.PerceptualHash != "p1:none", cancellationToken),
        PdfsChecked = await _context.ClaimDocuments.CountAsync(d => d.FileName.EndsWith(".pdf"), cancellationToken),
        model.Labels,
        model.FraudConfirmed,
        model.Cleared,
        model.Needed,
        MinimumOfEach = FraudModel.MinimumOfEach,
        Model = model.Model is { } m ? new { m.TrainedAt, m.Labels, m.FraudConfirmed, m.Cleared, m.Accuracy } : null,
    };
}
