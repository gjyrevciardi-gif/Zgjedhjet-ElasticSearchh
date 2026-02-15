using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using APIzgjedhjet.Data;
using APIzgjedhjet.Entities;
using APIzgjedhjet.Enums;

namespace APIzgjedhjet.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class ZgjedhjetController : ControllerBase
    {
        private readonly LifeDbContext _context;

        public ZgjedhjetController(LifeDbContext context)
        {
            _context = context;
        }

        [HttpPost("import")]
        public async Task<IActionResult> ImportCsv(IFormFile file)
        {
            if (file == null || file.Length == 0)
                return BadRequest(new { success = false, message = "CSV file is required" });

            int csvRowsCount = 0;
            try
            {
                using var reader = new StreamReader(file.OpenReadStream());
                await reader.ReadLineAsync();

                while (await reader.ReadLineAsync() is string line)
                {
                    var v = line.Split(',');
                    if (v.Length < 5) continue;

                    var kategoriaStr = v[0].Trim();
                    var komunaStr = v[1].Trim().Replace(" ", "_");

                    Enum.TryParse<Kategoria>(kategoriaStr, out var kat);
                    Enum.TryParse<Komuna>(komunaStr, out var kom);

                    for (int i = 4; i < v.Length; i++)
                    {
                        if (int.TryParse(v[i], out int vota) && vota > 0)
                        {
                            _context.Zgjedhjet.Add(new Zgjedhjet
                            {
                                Kategoria = kat,
                                Komuna = kom,
                                Qendra_e_Votimit = v[2].Trim(),
                                VendVotimi = v[3].Trim(),
                                Partia = (Partia)(i - 3),
                                NrVotave = vota
                            });
                        }
                    }
                    csvRowsCount++;
                }
                await _context.SaveChangesAsync();
                return Ok(new { success = true, message = $"Successfully imported {csvRowsCount} records", recordsImported = csvRowsCount, errors = new string[] { } });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { success = false, message = ex.Message });
            }
        }
        [HttpGet]
        public async Task<IActionResult> Get(
            [FromQuery] Kategoria? kategoria,
            [FromQuery] Komuna? komuna,
            [FromQuery] string? qendra_e_votimit,
            [FromQuery] string? vendVotimi,
            [FromQuery] Partia? partia)
        {
            var query = _context.Zgjedhjet.AsQueryable();

            // VALIDIMI PËR QENDRËN
            if (!string.IsNullOrEmpty(qendra_e_votimit))
            {
                var ekziston = await _context.Zgjedhjet.AnyAsync(x => x.Qendra_e_Votimit == qendra_e_votimit);
                if (!ekziston)
                {
                    // Kjo e ndalon kodin këtu dhe nuk tregon asnjë rezultat tjetër!
                    return NotFound(new { message = "Qendra e votimit nuk ekziston" });
                }
                query = query.Where(x => x.Qendra_e_Votimit == qendra_e_votimit);
            }

            // VALIDIMI PËR VENDVOTIMIN
            if (!string.IsNullOrEmpty(vendVotimi))
            {
                var ekziston = await _context.Zgjedhjet.AnyAsync(x => x.VendVotimi == vendVotimi);
                if (!ekziston)
                {
                    // Edhe kjo e ndalon kodin menjëherë
                    return NotFound(new { message = "Vendvotimi nuk ekziston" });
                }
                query = query.Where(x => x.VendVotimi == vendVotimi);
            }

            // Vetëm nëse kalojnë validimet më lart, kodi vjen deri këtu:
            if (kategoria.HasValue && kategoria != Kategoria.TeGjitha) query = query.Where(x => x.Kategoria == kategoria);
            if (komuna.HasValue && komuna != Komuna.TeGjitha) query = query.Where(x => x.Komuna == komuna);

            // Agregimi i rezultateve (Kjo nuk do të ekzekutohet nëse kthehet 404 më lart)
            if (partia.HasValue && partia != Partia.TeGjitha)
            {
                var total = await query.Where(x => x.Partia == partia).SumAsync(x => x.NrVotave);
                return Ok(new { results = new[] { new { partia = partia.ToString(), totalVota = total } } });
            }

            var results = await query.GroupBy(x => x.Partia)
                .Select(g => new { partia = g.Key.ToString(), totalVota = g.Sum(v => v.NrVotave) })
                .OrderBy(x => x.partia)
                .ToListAsync();

            return Ok(new { results });
        }

    }
}
