using Microsoft.AspNetCore.Mvc;
using MonitoraUFF_API.Application;
using MonitoraUFF_API.Application.DTOs;
using MonitoraUFF_API.Core.Entities;
using MonitoraUFF_API.Core.Interfaces;

namespace MonitoraUFF_API.Controllers;

/// <summary>Cadastro das instâncias ZoneMinder integradas (RF01 e RF02).</summary>
[ApiController]
[Route("api/zoneminder-instances")]
public class ZoneminderController : ControllerBase
{
    private readonly IZoneminderRepository _zoneminderRepository;
    private readonly IRecordingCatalogService _catalog;
    private readonly ILogger<ZoneminderController> _logger;

    public ZoneminderController(IZoneminderRepository zoneminderRepository, IRecordingCatalogService catalog,
        ILogger<ZoneminderController> logger)
    {
        _zoneminderRepository = zoneminderRepository;
        _catalog = catalog;
        _logger = logger;
    }

    [HttpGet]
    public async Task<ActionResult<IEnumerable<ZoneminderInstanceDto>>> GetAll()
    {
        var instances = await _zoneminderRepository.GetAllAsync();
        return Ok(instances.Select(i => i.ToDto()));
    }

    [HttpGet("{id:int}")]
    public async Task<ActionResult<ZoneminderInstanceDto>> GetById(int id)
    {
        var instance = await _zoneminderRepository.GetByIdAsync(id);
        return instance is null ? NotFound() : Ok(instance.ToDto());
    }

    /// <summary>Cadastra a instância e importa imediatamente suas câmeras.</summary>
    [HttpPost]
    public async Task<ActionResult<ZoneminderInstanceDto>> Create(UpdateZoneminderInstanceDto dto, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(dto.Password))
        {
            return BadRequest("A senha da instância é obrigatória no cadastro.");
        }

        // Atenção: a senha da instância é guardada sem cifragem. O backend precisa do valor
        // original para se autenticar, então ela não pode virar hash; a proteção adequada é
        // cifrá-la com chave fora do banco (Data Protection API ou cofre de segredos).
        var instance = new ZoneminderInstance { UrlServer = dto.UrlServer.TrimEnd('/'), User = dto.User, Password = dto.Password };
        await _zoneminderRepository.AddAsync(instance);
        await TrySyncCamerasAsync(instance, ct);
        return CreatedAtAction(nameof(GetById), new { id = instance.Id }, instance.ToDto());
    }

    [HttpPut("{id:int}")]
    public async Task<ActionResult<ZoneminderInstanceDto>> Update(int id, UpdateZoneminderInstanceDto dto, CancellationToken ct)
    {
        var instance = await _zoneminderRepository.GetByIdAsync(id);
        if (instance is null)
        {
            return NotFound();
        }

        instance.UrlServer = dto.UrlServer.TrimEnd('/');
        instance.User = dto.User;
        // Senha em branco mantém a atual, para que a interface não precise conhecê-la.
        if (!string.IsNullOrEmpty(dto.Password))
        {
            instance.Password = dto.Password;
        }

        await _zoneminderRepository.UpdateAsync(instance);
        await TrySyncCamerasAsync(instance, ct);
        return Ok(instance.ToDto());
    }

    /// <summary>Remove a instância; suas câmeras e o catálogo correspondente são removidos em cascata.</summary>
    [HttpDelete("{id:int}")]
    public async Task<IActionResult> Delete(int id)
    {
        if (await _zoneminderRepository.GetByIdAsync(id) is null)
        {
            return NotFound();
        }

        await _zoneminderRepository.DeleteAsync(id);
        return NoContent();
    }

    private async Task TrySyncCamerasAsync(ZoneminderInstance instance, CancellationToken ct)
    {
        try
        {
            await _catalog.SyncCamerasAsync(instance, ct);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            // O cadastro vale mesmo que a instância esteja fora; a sincronização periódica tenta de novo.
            _logger.LogWarning(ex, "Instância {InstanceUrl} cadastrada, mas as câmeras não puderam ser importadas agora.", instance.UrlServer);
        }
    }
}
