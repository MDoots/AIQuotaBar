namespace AIQuotaBar.Providers.ClaudeCode;

using System.Text.Json;

/// <summary>Builds the user-pasted settings fragment for the Claude statusLine bridge.</summary>
public static class ClaudeStatusLineSetup
{
    // Keep the source readable here. Flatten it into one quoted argument for the status-line shell.
    private const string Hook = """
        const fs = require('node:fs');
        const path = require('node:path');
        function windowFields(window) {
            if (!window || !Number.isFinite(window.used_percentage) || window.used_percentage < 0 ||
                window.used_percentage > 100 || !['number', 'string'].includes(typeof window.resets_at)) return null;
            return { used_percentage: window.used_percentage, resets_at: window.resets_at };
        }
        function writeStatus(input) {
            const model = typeof input.model?.display_name === 'string'
                ? input.model.display_name.replace(/[\u0000-\u001f\u007f]/g, ' ').trim().slice(0, 32) : '';
            const five = windowFields(input.rate_limits?.five_hour);
            const week = windowFields(input.rate_limits?.seven_day);
            const percent = String.fromCharCode(37);
            console.log([model || 'Claude', five && ('5h ' + five.used_percentage + percent),
                week && ('7d ' + week.used_percentage + percent)].filter(Boolean).join(' · '));
            const local = process.env.LOCALAPPDATA;
            if (!local || local.startsWith('\\\\')) return;
            const directory = path.join(local, 'AIQuotaBar');
            const file = path.join(directory, 'claude-statusline.json');
            fs.mkdirSync(directory, { recursive: true });
            if (fs.lstatSync(directory).isSymbolicLink() || fs.lstatSync(file, { throwIfNoEntry: false })?.isSymbolicLink()) return;
            const cache = { rate_limits: { five_hour: five, seven_day: week },
                model: { display_name: model }, updated_at: new Date().toISOString() };
            const temp = file + '.' + require('node:crypto').randomUUID() + '.tmp';
            try {
                fs.writeFileSync(temp, JSON.stringify(cache), { encoding: 'utf8', mode: 0o600, flag: 'wx' });
                fs.renameSync(temp, file);
            } finally { fs.rmSync(temp, { force: true }); }
        }
        let input = '';
        process.stdin.setEncoding('utf8').on('data', chunk => {
            if (input !== null) input = input.length + chunk.length <= 65536 ? input + chunk : null;
        }).on('end', () => { if (input) { try { writeStatus(JSON.parse(input)); } catch {} } });
        """;

    private static string NodeCommand => string.Join(" ", Hook.Split('\n').Select(line => line.Trim()));

    public static string CreateJsonFragment() => JsonSerializer.Serialize(new
    {
        statusLine = new { type = "command", command = "node -e \"" + NodeCommand + "\"" }
    }, new JsonSerializerOptions { WriteIndented = true });
}
