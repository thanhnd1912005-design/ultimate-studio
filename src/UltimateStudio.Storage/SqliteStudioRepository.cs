using System.Globalization;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using UltimateStudio.Core.Contracts;
using UltimateStudio.Core.Models;

namespace UltimateStudio.Storage;

public sealed class SqliteStudioRepository : IStudioRepository
{
    private readonly string _dbPath;
    private readonly string _connectionString;

    public SqliteStudioRepository(string dbPath)
    {
        _dbPath = dbPath;
        var dir = Path.GetDirectoryName(dbPath);
        if (!string.IsNullOrWhiteSpace(dir))
        {
            Directory.CreateDirectory(dir);
        }

        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = true
        }.ToString();
    }

    private async Task<SqliteConnection> OpenAsync(CancellationToken ct)
    {
        var conn = new SqliteConnection(_connectionString);
        await conn.OpenAsync(ct);
        await using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=5000;";
        await pragma.ExecuteNonQueryAsync(ct);
        return conn;
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);

        await using (var cmd = conn.CreateCommand())
        {
            cmd.CommandText = """
                CREATE TABLE IF NOT EXISTS schema_migrations (
                    version INTEGER PRIMARY KEY,
                    name TEXT NOT NULL,
                    applied_at TEXT NOT NULL
                );
                """;
            await cmd.ExecuteNonQueryAsync(ct);
        }

        var currentVersion = await GetCurrentSchemaVersionAsync(conn, ct);
        if (currentVersion < 1)
        {
            await ApplyMigrationV1Async(conn, ct);
            currentVersion = 1;
        }

        if (currentVersion < 2)
        {
            if (File.Exists(_dbPath))
            {
                File.Copy(_dbPath, $"{_dbPath}.bak.v{currentVersion}", overwrite: true);
            }

            await ApplyMigrationV2Async(conn, ct);
            currentVersion = 2;
        }

        if (currentVersion < 3)
        {
            if (File.Exists(_dbPath))
            {
                File.Copy(_dbPath, $"{_dbPath}.bak.v{currentVersion}", overwrite: true);
            }

            await ApplyMigrationV3Async(conn, ct);
            currentVersion = 3;
        }

        if (currentVersion < 4)
        {
            if (File.Exists(_dbPath))
            {
                File.Copy(_dbPath, $"{_dbPath}.bak.v{currentVersion}", overwrite: true);
            }

            await ApplyMigrationV4Async(conn, ct);
            currentVersion = 4;
        }

        if (currentVersion < 5)
        {
            if (File.Exists(_dbPath))
            {
                File.Copy(_dbPath, $"{_dbPath}.bak.v{currentVersion}", overwrite: true);
            }

            await ApplyMigrationV5Async(conn, ct);
            currentVersion = 5;
        }

        if (currentVersion < 6)
        {
            if (File.Exists(_dbPath))
            {
                File.Copy(_dbPath, $"{_dbPath}.bak.v{currentVersion}", overwrite: true);
            }

            await ApplyMigrationV6Async(conn, ct);
        }
    }

    private static async Task<int> GetCurrentSchemaVersionAsync(SqliteConnection conn, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_migrations;";
        var scalar = await cmd.ExecuteScalarAsync(ct);
        return Convert.ToInt32(scalar, CultureInfo.InvariantCulture);
    }

    private static async Task ApplyMigrationV1Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS projects (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                description TEXT NOT NULL,
                default_provider_id TEXT NULL,
                default_account_id TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS provider_configs (
                id TEXT PRIMARY KEY,
                display_name TEXT NOT NULL,
                integration_mode TEXT NOT NULL,
                base_url TEXT NOT NULL,
                is_enabled INTEGER NOT NULL,
                catalog_version TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS model_capabilities (
                id TEXT NOT NULL,
                provider_id TEXT NOT NULL,
                display_name TEXT NOT NULL,
                supports_t2v INTEGER NOT NULL,
                supports_i2v INTEGER NOT NULL,
                supported_durations_json TEXT NOT NULL,
                supported_ratios_json TEXT NOT NULL,
                supported_resolutions_json TEXT NOT NULL,
                supports_audio INTEGER NOT NULL,
                pricing_unit TEXT NOT NULL,
                estimated_unit_price REAL NULL,
                quota_scope TEXT NOT NULL,
                last_verified TEXT NOT NULL,
                doc_url TEXT NOT NULL,
                PRIMARY KEY (provider_id, id),
                FOREIGN KEY (provider_id) REFERENCES provider_configs(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS account_references (
                id TEXT PRIMARY KEY,
                provider_id TEXT NOT NULL,
                label TEXT NOT NULL,
                auth_type TEXT NOT NULL,
                secret_ref TEXT NOT NULL,
                status TEXT NOT NULL,
                scope_note TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS budget_policies (
                project_id TEXT PRIMARY KEY,
                mode TEXT NOT NULL,
                approved_limit_usd REAL NOT NULL,
                allow_unknown_cost INTEGER NOT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS budget_ledger (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                job_id TEXT NULL,
                entry_type TEXT NOT NULL,
                amount REAL NOT NULL,
                unit TEXT NOT NULL,
                note TEXT NOT NULL,
                created_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS jobs (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                provider_id TEXT NOT NULL,
                model_id TEXT NOT NULL,
                account_id TEXT NULL,
                origin_type TEXT NOT NULL,
                status TEXT NOT NULL,
                idempotency_key TEXT NOT NULL UNIQUE,
                request_fingerprint TEXT NOT NULL,
                prompt TEXT NOT NULL,
                input_image_path TEXT NULL,
                params_json TEXT NOT NULL,
                provider_job_id TEXT NULL,
                estimated_cost REAL NULL,
                actual_cost REAL NULL,
                cost_unit TEXT NOT NULL,
                error_category TEXT NOT NULL,
                error_message TEXT NULL,
                asset_id TEXT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS assets (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                job_id TEXT NULL,
                origin_type TEXT NOT NULL,
                relative_path TEXT NOT NULL,
                full_path TEXT NOT NULL,
                sha256 TEXT NOT NULL,
                size_bytes INTEGER NOT NULL,
                mime_type TEXT NOT NULL,
                metadata_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS checkpoints (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                job_id TEXT NOT NULL,
                step TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (1, 'initial_mvp_r1_schema', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationV2Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var alterStatements = new[]
        {
            "ALTER TABLE model_capabilities ADD COLUMN task_type TEXT NOT NULL DEFAULT 'VideoGeneration';",
            "ALTER TABLE model_capabilities ADD COLUMN cost_source TEXT NOT NULL DEFAULT 'PaidApi';",
            "ALTER TABLE model_capabilities ADD COLUMN is_enabled INTEGER NOT NULL DEFAULT 1;",
            "ALTER TABLE model_capabilities ADD COLUMN is_default INTEGER NOT NULL DEFAULT 0;",
            "ALTER TABLE model_capabilities ADD COLUMN fallback_model_key TEXT NULL;",
            "ALTER TABLE model_capabilities ADD COLUMN runtime_status TEXT NOT NULL DEFAULT 'NotRunLive';",
            "ALTER TABLE model_capabilities ADD COLUMN supports_first_last_frame INTEGER NOT NULL DEFAULT 0;",
            "ALTER TABLE model_capabilities ADD COLUMN supports_ref2v INTEGER NOT NULL DEFAULT 0;",
            "ALTER TABLE model_capabilities ADD COLUMN voices_json TEXT NOT NULL DEFAULT '[]';"
        };

        foreach (var sql in alterStatements)
        {
            await using var alterCmd = conn.CreateCommand();
            alterCmd.Transaction = tx;
            alterCmd.CommandText = sql;
            await alterCmd.ExecuteNonQueryAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS stage_routing (
                task_type TEXT PRIMARY KEY,
                primary_provider_id TEXT NOT NULL,
                primary_model_id TEXT NOT NULL,
                fallback_provider_id TEXT NULL,
                fallback_model_id TEXT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS script_scenes (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                scene_index INTEGER NOT NULL,
                title TEXT NOT NULL,
                visual_prompt TEXT NOT NULL,
                dialogue TEXT NOT NULL,
                speaker TEXT NOT NULL,
                duration_sec INTEGER NOT NULL,
                storyboard_asset_id TEXT NULL,
                video_job_id TEXT NULL,
                audio_asset_id TEXT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (2, 'ai_model_center_and_pipeline_v2', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationV3Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        await using (var alter = conn.CreateCommand())
        {
            alter.Transaction = tx;
            alter.CommandText = "ALTER TABLE model_capabilities ADD COLUMN supports_seed INTEGER NOT NULL DEFAULT 0;";
            await alter.ExecuteNonQueryAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS characters (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                name TEXT NOT NULL,
                role TEXT NOT NULL,
                appearance_description TEXT NOT NULL,
                outfit_description TEXT NOT NULL,
                voice_name TEXT NOT NULL,
                reference_image_asset_id TEXT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            CREATE TABLE IF NOT EXISTS app_settings (
                key TEXT PRIMARY KEY,
                value TEXT NULL,
                updated_at TEXT NOT NULL
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (3, 'characters_and_app_settings_v3', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationV4Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        var alters = new[]
        {
            "ALTER TABLE model_capabilities ADD COLUMN required_channel TEXT NOT NULL DEFAULT 'OtherProvider';",
            "ALTER TABLE model_capabilities ADD COLUMN adapter_supported INTEGER NOT NULL DEFAULT 1;",
            "ALTER TABLE model_capabilities ADD COLUMN supports_vietnamese INTEGER NOT NULL DEFAULT 1;",
            "ALTER TABLE model_capabilities ADD COLUMN rate_limit_summary TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE model_capabilities ADD COLUMN input_token_limit INTEGER NOT NULL DEFAULT 0;",
            "ALTER TABLE model_capabilities ADD COLUMN output_token_limit INTEGER NOT NULL DEFAULT 0;",
            "ALTER TABLE model_capabilities ADD COLUMN notes TEXT NOT NULL DEFAULT '';",
            "ALTER TABLE account_references ADD COLUMN channel_type TEXT NOT NULL DEFAULT 'OtherProvider';",
            "ALTER TABLE account_references ADD COLUMN external_project_id TEXT NULL;",
            "ALTER TABLE account_references ADD COLUMN last_synced_at TEXT NULL;",
            "ALTER TABLE budget_policies ADD COLUMN routing_mode TEXT NOT NULL DEFAULT 'FreeMode';",
            "ALTER TABLE script_scenes ADD COLUMN camera_movement TEXT NULL;",
            "ALTER TABLE script_scenes ADD COLUMN action_description TEXT NULL;",
            "ALTER TABLE script_scenes ADD COLUMN negative_prompt TEXT NULL;",
            "ALTER TABLE script_scenes ADD COLUMN audio_instruction TEXT NULL;",
            "ALTER TABLE script_scenes ADD COLUMN aspect_ratio TEXT NOT NULL DEFAULT '9:16';"
        };

        foreach (var sql in alters)
        {
            await using var alter = conn.CreateCommand();
            alter.Transaction = tx;
            alter.CommandText = sql;
            await alter.ExecuteNonQueryAsync(ct);
        }

        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS account_discovered_models (
                account_id TEXT NOT NULL,
                provider_id TEXT NOT NULL,
                model_id TEXT NOT NULL,
                display_name TEXT NOT NULL,
                supported_methods_json TEXT NOT NULL,
                input_token_limit INTEGER NOT NULL,
                output_token_limit INTEGER NOT NULL,
                is_catalog_match INTEGER NOT NULL,
                is_adapter_supported INTEGER NOT NULL,
                is_deprecated INTEGER NOT NULL,
                entitled_for_use INTEGER NULL,
                effective_status TEXT NOT NULL,
                discovered_at TEXT NOT NULL,
                PRIMARY KEY (account_id, model_id),
                FOREIGN KEY (account_id) REFERENCES account_references(id) ON DELETE CASCADE
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (4, 'google_ecosystem_discovery_and_router_v4', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationV5Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS production_templates (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL,
                is_built_in INTEGER NOT NULL,
                payload_json TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS production_workflow_runs (
                id TEXT PRIMARY KEY,
                project_id TEXT NOT NULL,
                mode TEXT NOT NULL,
                current_stage TEXT NOT NULL,
                payload_json TEXT NOT NULL,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (project_id) REFERENCES projects(id) ON DELETE CASCADE
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (5, 'creator_core_templates_and_workflow_orchestrator_v5', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    private static async Task ApplyMigrationV6Async(SqliteConnection conn, CancellationToken ct)
    {
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS ai_response_cache (
                cache_key TEXT PRIMARY KEY,
                task_type TEXT NOT NULL,
                provider_id TEXT NOT NULL,
                model_id TEXT NOT NULL,
                asset_id TEXT NULL,
                payload_json TEXT NULL,
                prompt_tokens INTEGER NOT NULL DEFAULT 0,
                output_tokens INTEGER NOT NULL DEFAULT 0,
                created_at TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS provider_usage_stats (
                provider_id TEXT NOT NULL,
                model_id TEXT NOT NULL,
                account_id TEXT NOT NULL,
                usage_date_utc TEXT NOT NULL,
                request_count INTEGER NOT NULL DEFAULT 0,
                cache_hit_count INTEGER NOT NULL DEFAULT 0,
                failure_count INTEGER NOT NULL DEFAULT 0,
                prompt_tokens INTEGER NOT NULL DEFAULT 0,
                output_tokens INTEGER NOT NULL DEFAULT 0,
                updated_at TEXT NOT NULL,
                PRIMARY KEY (provider_id, model_id, account_id, usage_date_utc)
            );

            INSERT INTO schema_migrations (version, name, applied_at)
            VALUES (6, 'gemini_cache_and_usage_stats_v6', $now);
            """;
        cmd.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<Project>> ListProjectsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description, default_provider_id, default_account_id, created_at, updated_at FROM projects ORDER BY updated_at DESC;";
        var list = new List<Project>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadProject(r));
        }

        return list;
    }

    public async Task<Project?> GetProjectAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, name, description, default_provider_id, default_account_id, created_at, updated_at FROM projects WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", projectId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadProject(r) : null;
    }

    public async Task SaveProjectAsync(Project project, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO projects (id, name, description, default_provider_id, default_account_id, created_at, updated_at)
            VALUES ($id, $name, $desc, $dp, $da, $ca, $ua)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                description = excluded.description,
                default_provider_id = excluded.default_provider_id,
                default_account_id = excluded.default_account_id,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", project.Id);
        cmd.Parameters.AddWithValue("$name", project.Name);
        cmd.Parameters.AddWithValue("$desc", project.Description);
        cmd.Parameters.AddWithValue("$dp", (object?)project.DefaultProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$da", (object?)project.DefaultAccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", project.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$ua", project.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task UpsertCatalogAsync(
        IReadOnlyList<ProviderConfig> providers,
        IReadOnlyList<ModelCapability> models,
        CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);

        foreach (var p in providers)
        {
            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText = """
                INSERT INTO provider_configs (id, display_name, integration_mode, base_url, is_enabled, catalog_version, updated_at)
                VALUES ($id, $dn, $im, $bu, $en, $cv, $ua)
                ON CONFLICT(id) DO UPDATE SET
                    display_name = excluded.display_name,
                    integration_mode = excluded.integration_mode,
                    base_url = excluded.base_url,
                    is_enabled = excluded.is_enabled,
                    catalog_version = excluded.catalog_version,
                    updated_at = excluded.updated_at;
                """;
            cmd.Parameters.AddWithValue("$id", p.Id);
            cmd.Parameters.AddWithValue("$dn", p.DisplayName);
            cmd.Parameters.AddWithValue("$im", p.IntegrationMode.ToString());
            cmd.Parameters.AddWithValue("$bu", p.BaseUrl);
            cmd.Parameters.AddWithValue("$en", p.IsEnabled ? 1 : 0);
            cmd.Parameters.AddWithValue("$cv", p.CatalogVersion);
            cmd.Parameters.AddWithValue("$ua", p.UpdatedAt.ToString("O"));
            await cmd.ExecuteNonQueryAsync(ct);
        }

        foreach (var m in models)
        {
            await UpsertModelCommandAsync(conn, tx, m, preserveUserOverrides: true, ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<ModelCapability>> ListStoredModelsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, provider_id, display_name, supports_t2v, supports_i2v,
                   supported_durations_json, supported_ratios_json, supported_resolutions_json,
                   supports_audio, pricing_unit, estimated_unit_price, quota_scope, last_verified, doc_url,
                   task_type, cost_source, is_enabled, is_default, fallback_model_key, runtime_status,
                   supports_first_last_frame, supports_ref2v, voices_json, supports_seed,
                   required_channel, adapter_supported, supports_vietnamese, rate_limit_summary,
                   input_token_limit, output_token_limit, notes
            FROM model_capabilities
            ORDER BY task_type, provider_id, display_name;
            """;
        var list = new List<ModelCapability>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ModelCapability(
                Id: r.GetString(0),
                ProviderId: r.GetString(1),
                DisplayName: r.GetString(2),
                SupportsT2V: r.GetInt32(3) == 1,
                SupportsI2V: r.GetInt32(4) == 1,
                SupportedDurationsSec: JsonSerializer.Deserialize<List<int>>(r.GetString(5)) ?? [],
                SupportedRatios: JsonSerializer.Deserialize<List<string>>(r.GetString(6)) ?? [],
                SupportedResolutions: JsonSerializer.Deserialize<List<string>>(r.GetString(7)) ?? [],
                SupportsAudio: r.GetInt32(8) == 1,
                PricingUnit: r.GetString(9),
                EstimatedUnitPrice: r.IsDBNull(10) ? null : Convert.ToDecimal(r.GetDouble(10), CultureInfo.InvariantCulture),
                QuotaScope: r.GetString(11),
                LastVerified: r.GetString(12),
                DocUrl: r.GetString(13),
                TaskType: Enum.TryParse<ModelTaskType>(r.GetString(14), true, out var tt) ? tt : ModelTaskType.VideoGeneration,
                CostSource: Enum.TryParse<CostSourceType>(r.GetString(15), true, out var cs) ? cs : CostSourceType.PaidApi,
                IsEnabled: r.GetInt32(16) == 1,
                IsDefaultForTask: r.GetInt32(17) == 1,
                FallbackModelKey: r.IsDBNull(18) ? null : r.GetString(18),
                RuntimeStatus: Enum.TryParse<ModelRuntimeStatus>(r.GetString(19), true, out var rs) ? rs : ModelRuntimeStatus.NotRunLive,
                SupportsFirstLastFrame: r.GetInt32(20) == 1,
                SupportsReferenceToVideo: r.GetInt32(21) == 1,
                AvailableVoices: JsonSerializer.Deserialize<List<string>>(r.GetString(22)) ?? [],
                SupportsSeed: r.GetInt32(23) == 1,
                RequiredChannel: Enum.TryParse<GoogleAccessChannel>(r.GetString(24), true, out var rc) ? rc : GoogleAccessChannel.OtherProvider,
                AdapterSupported: r.GetInt32(25) == 1,
                SupportsVietnamese: r.GetInt32(26) == 1,
                RateLimitSummary: r.GetString(27),
                InputTokenLimit: r.GetInt32(28),
                OutputTokenLimit: r.GetInt32(29),
                Notes: r.GetString(30)));
        }

        return list;
    }

    public async Task SaveModelCapabilityAsync(ModelCapability model, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await UpsertModelCommandAsync(conn, tx, model, preserveUserOverrides: false, ct);
        await tx.CommitAsync(ct);
    }

    public async Task DeleteModelCapabilityAsync(string providerId, string modelId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM model_capabilities WHERE provider_id = $pid AND id = $id;";
        cmd.Parameters.AddWithValue("$pid", providerId);
        cmd.Parameters.AddWithValue("$id", modelId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<StageRoutingConfig>> ListStageRoutingsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT task_type, primary_provider_id, primary_model_id, fallback_provider_id, fallback_model_id, updated_at FROM stage_routing;";
        var list = new List<StageRoutingConfig>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new StageRoutingConfig(
                TaskType: Enum.Parse<ModelTaskType>(r.GetString(0), true),
                PrimaryProviderId: r.GetString(1),
                PrimaryModelId: r.GetString(2),
                FallbackProviderId: r.IsDBNull(3) ? null : r.GetString(3),
                FallbackModelId: r.IsDBNull(4) ? null : r.GetString(4),
                UpdatedAt: DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task SaveStageRoutingAsync(StageRoutingConfig routing, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO stage_routing (task_type, primary_provider_id, primary_model_id, fallback_provider_id, fallback_model_id, updated_at)
            VALUES ($tt, $pp, $pm, $fp, $fm, $ua)
            ON CONFLICT(task_type) DO UPDATE SET
                primary_provider_id = excluded.primary_provider_id,
                primary_model_id = excluded.primary_model_id,
                fallback_provider_id = excluded.fallback_provider_id,
                fallback_model_id = excluded.fallback_model_id,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$tt", routing.TaskType.ToString());
        cmd.Parameters.AddWithValue("$pp", routing.PrimaryProviderId);
        cmd.Parameters.AddWithValue("$pm", routing.PrimaryModelId);
        cmd.Parameters.AddWithValue("$fp", (object?)routing.FallbackProviderId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$fm", (object?)routing.FallbackModelId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ua", routing.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<SceneDraft>> ListScenesAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, project_id, scene_index, title, visual_prompt, dialogue, speaker, duration_sec,
                   storyboard_asset_id, video_job_id, audio_asset_id, updated_at,
                   camera_movement, action_description, negative_prompt, audio_instruction, aspect_ratio
            FROM script_scenes
            WHERE project_id = $pid
            ORDER BY scene_index ASC;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        var list = new List<SceneDraft>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new SceneDraft(
                Id: r.GetString(0),
                ProjectId: r.GetString(1),
                SceneIndex: r.GetInt32(2),
                Title: r.GetString(3),
                VisualPrompt: r.GetString(4),
                Dialogue: r.GetString(5),
                Speaker: r.GetString(6),
                DurationSec: r.GetInt32(7),
                StoryboardAssetId: r.IsDBNull(8) ? null : r.GetString(8),
                VideoJobId: r.IsDBNull(9) ? null : r.GetString(9),
                AudioAssetId: r.IsDBNull(10) ? null : r.GetString(10),
                UpdatedAt: DateTimeOffset.Parse(r.GetString(11), CultureInfo.InvariantCulture),
                CameraMovement: r.IsDBNull(12) ? null : r.GetString(12),
                ActionDescription: r.IsDBNull(13) ? null : r.GetString(13),
                NegativePrompt: r.IsDBNull(14) ? null : r.GetString(14),
                AudioInstruction: r.IsDBNull(15) ? null : r.GetString(15),
                AspectRatio: r.GetString(16)));
        }

        return list;
    }

    public async Task SaveScenesAsync(string projectId, IReadOnlyList<SceneDraft> scenes, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM script_scenes WHERE project_id = $pid;";
            del.Parameters.AddWithValue("$pid", projectId);
            await del.ExecuteNonQueryAsync(ct);
        }

        foreach (var s in scenes)
        {
            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO script_scenes (
                    id, project_id, scene_index, title, visual_prompt, dialogue, speaker, duration_sec,
                    storyboard_asset_id, video_job_id, audio_asset_id, updated_at,
                    camera_movement, action_description, negative_prompt, audio_instruction, aspect_ratio)
                VALUES ($id, $pid, $idx, $title, $vp, $dlg, $spk, $dur, $sb, $vj, $aa, $ua, $cm, $ad, $np, $ai, $ar);
                """;
            ins.Parameters.AddWithValue("$id", s.Id);
            ins.Parameters.AddWithValue("$pid", projectId);
            ins.Parameters.AddWithValue("$idx", s.SceneIndex);
            ins.Parameters.AddWithValue("$title", s.Title);
            ins.Parameters.AddWithValue("$vp", s.VisualPrompt);
            ins.Parameters.AddWithValue("$dlg", s.Dialogue);
            ins.Parameters.AddWithValue("$spk", s.Speaker);
            ins.Parameters.AddWithValue("$dur", s.DurationSec);
            ins.Parameters.AddWithValue("$sb", (object?)s.StoryboardAssetId ?? DBNull.Value);
            ins.Parameters.AddWithValue("$vj", (object?)s.VideoJobId ?? DBNull.Value);
            ins.Parameters.AddWithValue("$aa", (object?)s.AudioAssetId ?? DBNull.Value);
            ins.Parameters.AddWithValue("$ua", s.UpdatedAt.ToString("O"));
            ins.Parameters.AddWithValue("$cm", (object?)s.CameraMovement ?? DBNull.Value);
            ins.Parameters.AddWithValue("$ad", (object?)s.ActionDescription ?? DBNull.Value);
            ins.Parameters.AddWithValue("$np", (object?)s.NegativePrompt ?? DBNull.Value);
            ins.Parameters.AddWithValue("$ai", (object?)s.AudioInstruction ?? DBNull.Value);
            ins.Parameters.AddWithValue("$ar", string.IsNullOrWhiteSpace(s.AspectRatio) ? "9:16" : s.AspectRatio);
            await ins.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    private static async Task UpsertModelCommandAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        ModelCapability m,
        bool preserveUserOverrides,
        CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = preserveUserOverrides
            ? """
              INSERT INTO model_capabilities (
                  id, provider_id, display_name, supports_t2v, supports_i2v,
                  supported_durations_json, supported_ratios_json, supported_resolutions_json,
                  supports_audio, pricing_unit, estimated_unit_price, quota_scope, last_verified, doc_url,
                  task_type, cost_source, is_enabled, is_default, fallback_model_key, runtime_status,
                  supports_first_last_frame, supports_ref2v, voices_json, supports_seed,
                  required_channel, adapter_supported, supports_vietnamese, rate_limit_summary,
                  input_token_limit, output_token_limit, notes)
              VALUES ($id, $pid, $dn, $t2v, $i2v, $dur, $rat, $res, $aud, $pu, $up, $qs, $lv, $du,
                      $tt, $cs, $en, $def, $fb, $rs, $flf, $r2v, $vj, $ss,
                      $rc, $asup, $svi, $rl, $itl, $otl, $nts)
              ON CONFLICT(provider_id, id) DO UPDATE SET
                  display_name = excluded.display_name,
                  supports_t2v = excluded.supports_t2v,
                  supports_i2v = excluded.supports_i2v,
                  supported_durations_json = excluded.supported_durations_json,
                  supported_ratios_json = excluded.supported_ratios_json,
                  supported_resolutions_json = excluded.supported_resolutions_json,
                  supports_audio = excluded.supports_audio,
                  pricing_unit = excluded.pricing_unit,
                  estimated_unit_price = excluded.estimated_unit_price,
                  quota_scope = excluded.quota_scope,
                  last_verified = excluded.last_verified,
                  doc_url = excluded.doc_url,
                  task_type = excluded.task_type,
                  cost_source = excluded.cost_source,
                  supports_first_last_frame = excluded.supports_first_last_frame,
                  supports_ref2v = excluded.supports_ref2v,
                  voices_json = excluded.voices_json,
                  supports_seed = excluded.supports_seed,
                  required_channel = excluded.required_channel,
                  adapter_supported = excluded.adapter_supported,
                  supports_vietnamese = excluded.supports_vietnamese,
                  rate_limit_summary = excluded.rate_limit_summary,
                  input_token_limit = excluded.input_token_limit,
                  output_token_limit = excluded.output_token_limit,
                  notes = excluded.notes;
              """
            : """
              INSERT INTO model_capabilities (
                  id, provider_id, display_name, supports_t2v, supports_i2v,
                  supported_durations_json, supported_ratios_json, supported_resolutions_json,
                  supports_audio, pricing_unit, estimated_unit_price, quota_scope, last_verified, doc_url,
                  task_type, cost_source, is_enabled, is_default, fallback_model_key, runtime_status,
                  supports_first_last_frame, supports_ref2v, voices_json, supports_seed,
                  required_channel, adapter_supported, supports_vietnamese, rate_limit_summary,
                  input_token_limit, output_token_limit, notes)
              VALUES ($id, $pid, $dn, $t2v, $i2v, $dur, $rat, $res, $aud, $pu, $up, $qs, $lv, $du,
                      $tt, $cs, $en, $def, $fb, $rs, $flf, $r2v, $vj, $ss,
                      $rc, $asup, $svi, $rl, $itl, $otl, $nts)
              ON CONFLICT(provider_id, id) DO UPDATE SET
                  display_name = excluded.display_name,
                  supports_t2v = excluded.supports_t2v,
                  supports_i2v = excluded.supports_i2v,
                  supported_durations_json = excluded.supported_durations_json,
                  supported_ratios_json = excluded.supported_ratios_json,
                  supported_resolutions_json = excluded.supported_resolutions_json,
                  supports_audio = excluded.supports_audio,
                  pricing_unit = excluded.pricing_unit,
                  estimated_unit_price = excluded.estimated_unit_price,
                  quota_scope = excluded.quota_scope,
                  last_verified = excluded.last_verified,
                  doc_url = excluded.doc_url,
                  task_type = excluded.task_type,
                  cost_source = excluded.cost_source,
                  is_enabled = excluded.is_enabled,
                  is_default = excluded.is_default,
                  fallback_model_key = excluded.fallback_model_key,
                  runtime_status = excluded.runtime_status,
                  supports_first_last_frame = excluded.supports_first_last_frame,
                  supports_ref2v = excluded.supports_ref2v,
                  voices_json = excluded.voices_json,
                  supports_seed = excluded.supports_seed,
                  required_channel = excluded.required_channel,
                  adapter_supported = excluded.adapter_supported,
                  supports_vietnamese = excluded.supports_vietnamese,
                  rate_limit_summary = excluded.rate_limit_summary,
                  input_token_limit = excluded.input_token_limit,
                  output_token_limit = excluded.output_token_limit,
                  notes = excluded.notes;
              """;
        cmd.Parameters.AddWithValue("$id", m.Id);
        cmd.Parameters.AddWithValue("$pid", m.ProviderId);
        cmd.Parameters.AddWithValue("$dn", m.DisplayName);
        cmd.Parameters.AddWithValue("$t2v", m.SupportsT2V ? 1 : 0);
        cmd.Parameters.AddWithValue("$i2v", m.SupportsI2V ? 1 : 0);
        cmd.Parameters.AddWithValue("$dur", JsonSerializer.Serialize(m.SupportedDurationsSec));
        cmd.Parameters.AddWithValue("$rat", JsonSerializer.Serialize(m.SupportedRatios));
        cmd.Parameters.AddWithValue("$res", JsonSerializer.Serialize(m.SupportedResolutions));
        cmd.Parameters.AddWithValue("$aud", m.SupportsAudio ? 1 : 0);
        cmd.Parameters.AddWithValue("$pu", m.PricingUnit);
        cmd.Parameters.AddWithValue("$up", m.EstimatedUnitPrice is null ? DBNull.Value : (double)m.EstimatedUnitPrice.Value);
        cmd.Parameters.AddWithValue("$qs", m.QuotaScope);
        cmd.Parameters.AddWithValue("$lv", m.LastVerified);
        cmd.Parameters.AddWithValue("$du", m.DocUrl);
        cmd.Parameters.AddWithValue("$tt", m.TaskType.ToString());
        cmd.Parameters.AddWithValue("$cs", m.CostSource.ToString());
        cmd.Parameters.AddWithValue("$en", m.IsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$def", m.IsDefaultForTask ? 1 : 0);
        cmd.Parameters.AddWithValue("$fb", (object?)m.FallbackModelKey ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$rs", m.RuntimeStatus.ToString());
        cmd.Parameters.AddWithValue("$flf", m.SupportsFirstLastFrame ? 1 : 0);
        cmd.Parameters.AddWithValue("$r2v", m.SupportsReferenceToVideo ? 1 : 0);
        cmd.Parameters.AddWithValue("$vj", JsonSerializer.Serialize(m.AvailableVoices ?? []));
        cmd.Parameters.AddWithValue("$ss", m.SupportsSeed ? 1 : 0);
        cmd.Parameters.AddWithValue("$rc", m.RequiredChannel.ToString());
        cmd.Parameters.AddWithValue("$asup", m.AdapterSupported ? 1 : 0);
        cmd.Parameters.AddWithValue("$svi", m.SupportsVietnamese ? 1 : 0);
        cmd.Parameters.AddWithValue("$rl", m.RateLimitSummary ?? "");
        cmd.Parameters.AddWithValue("$itl", m.InputTokenLimit);
        cmd.Parameters.AddWithValue("$otl", m.OutputTokenLimit);
        cmd.Parameters.AddWithValue("$nts", m.Notes ?? "");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<CharacterProfile>> ListCharactersAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, project_id, name, role, appearance_description, outfit_description, voice_name, reference_image_asset_id, updated_at FROM characters WHERE project_id = $pid ORDER BY name;";
        cmd.Parameters.AddWithValue("$pid", projectId);
        var list = new List<CharacterProfile>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new CharacterProfile(
                Id: r.GetString(0),
                ProjectId: r.GetString(1),
                Name: r.GetString(2),
                Role: r.GetString(3),
                AppearanceDescription: r.GetString(4),
                OutfitDescription: r.GetString(5),
                VoiceName: r.GetString(6),
                ReferenceImageAssetId: r.IsDBNull(7) ? null : r.GetString(7),
                UpdatedAt: DateTimeOffset.Parse(r.GetString(8), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task SaveCharacterAsync(CharacterProfile character, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO characters (id, project_id, name, role, appearance_description, outfit_description, voice_name, reference_image_asset_id, updated_at)
            VALUES ($id, $pid, $name, $role, $app, $out, $voice, $ref, $ua)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                role = excluded.role,
                appearance_description = excluded.appearance_description,
                outfit_description = excluded.outfit_description,
                voice_name = excluded.voice_name,
                reference_image_asset_id = excluded.reference_image_asset_id,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", character.Id);
        cmd.Parameters.AddWithValue("$pid", character.ProjectId);
        cmd.Parameters.AddWithValue("$name", character.Name);
        cmd.Parameters.AddWithValue("$role", character.Role);
        cmd.Parameters.AddWithValue("$app", character.AppearanceDescription);
        cmd.Parameters.AddWithValue("$out", character.OutfitDescription);
        cmd.Parameters.AddWithValue("$voice", character.VoiceName);
        cmd.Parameters.AddWithValue("$ref", (object?)character.ReferenceImageAssetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ua", character.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteCharacterAsync(string characterId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM characters WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", characterId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<string?> GetSettingAsync(string key, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT value FROM app_settings WHERE key = $k;";
        cmd.Parameters.AddWithValue("$k", key);
        var val = await cmd.ExecuteScalarAsync(ct);
        return val is DBNull or null ? null : Convert.ToString(val, CultureInfo.InvariantCulture);
    }

    public async Task SetSettingAsync(string key, string? value, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO app_settings (key, value, updated_at)
            VALUES ($k, $v, $ua)
            ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$k", key);
        cmd.Parameters.AddWithValue("$v", (object?)value ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ua", DateTimeOffset.UtcNow.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AccountReference>> ListAccountsAsync(string? providerId = null, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(providerId)
            ? "SELECT id, provider_id, label, auth_type, secret_ref, status, scope_note, created_at, updated_at, channel_type, external_project_id, last_synced_at FROM account_references ORDER BY provider_id, label;"
            : "SELECT id, provider_id, label, auth_type, secret_ref, status, scope_note, created_at, updated_at, channel_type, external_project_id, last_synced_at FROM account_references WHERE provider_id = $pid ORDER BY label;";
        if (!string.IsNullOrWhiteSpace(providerId))
        {
            cmd.Parameters.AddWithValue("$pid", providerId);
        }

        var list = new List<AccountReference>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadAccount(r));
        }

        return list;
    }

    public async Task<AccountReference?> GetAccountAsync(string accountId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, provider_id, label, auth_type, secret_ref, status, scope_note, created_at, updated_at, channel_type, external_project_id, last_synced_at FROM account_references WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", accountId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadAccount(r) : null;
    }

    public async Task SaveAccountAsync(AccountReference account, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO account_references (id, provider_id, label, auth_type, secret_ref, status, scope_note, created_at, updated_at, channel_type, external_project_id, last_synced_at)
            VALUES ($id, $pid, $lbl, $at, $sr, $st, $sn, $ca, $ua, $ct, $epid, $lsa)
            ON CONFLICT(id) DO UPDATE SET
                provider_id = excluded.provider_id,
                label = excluded.label,
                auth_type = excluded.auth_type,
                secret_ref = excluded.secret_ref,
                status = excluded.status,
                scope_note = excluded.scope_note,
                updated_at = excluded.updated_at,
                channel_type = excluded.channel_type,
                external_project_id = excluded.external_project_id,
                last_synced_at = excluded.last_synced_at;
            """;
        cmd.Parameters.AddWithValue("$id", account.Id);
        cmd.Parameters.AddWithValue("$pid", account.ProviderId);
        cmd.Parameters.AddWithValue("$lbl", account.Label);
        cmd.Parameters.AddWithValue("$at", account.AuthType);
        cmd.Parameters.AddWithValue("$sr", account.SecretRef);
        cmd.Parameters.AddWithValue("$st", account.Status.ToString());
        cmd.Parameters.AddWithValue("$sn", account.ScopeNote);
        cmd.Parameters.AddWithValue("$ca", account.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$ua", account.UpdatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$ct", account.ChannelType.ToString());
        cmd.Parameters.AddWithValue("$epid", (object?)account.ExternalProjectId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lsa", account.LastSyncedAt is null ? DBNull.Value : account.LastSyncedAt.Value.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteAccountAsync(string accountId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM account_references WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", accountId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<BudgetPolicy?> GetBudgetPolicyAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT project_id, mode, approved_limit_usd, allow_unknown_cost, updated_at, routing_mode FROM budget_policies WHERE project_id = $pid;";
        cmd.Parameters.AddWithValue("$pid", projectId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
        {
            return null;
        }

        return new BudgetPolicy(
            ProjectId: r.GetString(0),
            Mode: Enum.Parse<BudgetMode>(r.GetString(1), true),
            ApprovedLimitUsd: Convert.ToDecimal(r.GetDouble(2), CultureInfo.InvariantCulture),
            AllowUnknownCost: r.GetInt32(3) == 1,
            UpdatedAt: DateTimeOffset.Parse(r.GetString(4), CultureInfo.InvariantCulture),
            RoutingMode: Enum.TryParse<RoutingMode>(r.GetString(5), true, out var rm) ? rm : RoutingMode.FreeMode);
    }

    public async Task SaveBudgetPolicyAsync(BudgetPolicy policy, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO budget_policies (project_id, mode, approved_limit_usd, allow_unknown_cost, updated_at, routing_mode)
            VALUES ($pid, $mode, $lim, $unk, $ua, $rm)
            ON CONFLICT(project_id) DO UPDATE SET
                mode = excluded.mode,
                approved_limit_usd = excluded.approved_limit_usd,
                allow_unknown_cost = excluded.allow_unknown_cost,
                updated_at = excluded.updated_at,
                routing_mode = excluded.routing_mode;
            """;
        cmd.Parameters.AddWithValue("$pid", policy.ProjectId);
        cmd.Parameters.AddWithValue("$mode", policy.Mode.ToString());
        cmd.Parameters.AddWithValue("$lim", (double)policy.ApprovedLimitUsd);
        cmd.Parameters.AddWithValue("$unk", policy.AllowUnknownCost ? 1 : 0);
        cmd.Parameters.AddWithValue("$ua", policy.UpdatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$rm", policy.RoutingMode.ToString());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<BudgetLedgerEntry>> ListLedgerAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, project_id, job_id, entry_type, amount, unit, note, created_at FROM budget_ledger WHERE project_id = $pid ORDER BY created_at DESC;";
        cmd.Parameters.AddWithValue("$pid", projectId);
        var list = new List<BudgetLedgerEntry>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new BudgetLedgerEntry(
                Id: r.GetString(0),
                ProjectId: r.GetString(1),
                JobId: r.IsDBNull(2) ? null : r.GetString(2),
                EntryType: Enum.Parse<LedgerEntryType>(r.GetString(3), true),
                Amount: Convert.ToDecimal(r.GetDouble(4), CultureInfo.InvariantCulture),
                Unit: r.GetString(5),
                Note: r.GetString(6),
                CreatedAt: DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    public async Task<(bool Success, string? Reason)> TryReserveBudgetAtomicAsync(
        BudgetPolicy policy,
        BudgetLedgerEntry reserveEntry,
        CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        // IMMEDIATE transaction prevents concurrent parallel jobs from overspending the project cap.
        await using (var beginCmd = conn.CreateCommand())
        {
            beginCmd.CommandText = "BEGIN IMMEDIATE;";
            await beginCmd.ExecuteNonQueryAsync(ct);
        }

        try
        {
            decimal reserved = 0m;
            decimal spent = 0m;
            await using (var sumCmd = conn.CreateCommand())
            {
                sumCmd.CommandText = """
                    SELECT entry_type, COALESCE(SUM(amount), 0)
                    FROM budget_ledger
                    WHERE project_id = $pid AND unit = 'USD'
                    GROUP BY entry_type;
                    """;
                sumCmd.Parameters.AddWithValue("$pid", policy.ProjectId);
                await using var r = await sumCmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                {
                    var type = r.GetString(0);
                    var sum = Convert.ToDecimal(r.GetDouble(1), CultureInfo.InvariantCulture);
                    if (type.Equals(nameof(LedgerEntryType.Reserve), StringComparison.OrdinalIgnoreCase)) reserved += sum;
                    else if (type.Equals(nameof(LedgerEntryType.Release), StringComparison.OrdinalIgnoreCase)) reserved -= sum;
                    else if (type.Equals(nameof(LedgerEntryType.Commit), StringComparison.OrdinalIgnoreCase)) spent += sum;
                }
            }

            reserved = Math.Max(0m, reserved);
            var available = policy.ApprovedLimitUsd - reserved - spent;
            if (reserveEntry.Amount > available)
            {
                await using var rb = conn.CreateCommand();
                rb.CommandText = "ROLLBACK;";
                await rb.ExecuteNonQueryAsync(ct);
                return (false, $"Vượt ngân sách khả dụng: cần ${reserveEntry.Amount:F2} USD, còn lại ${Math.Max(0m, available):F2} USD.");
            }

            await using (var ins = conn.CreateCommand())
            {
                ins.CommandText = """
                    INSERT INTO budget_ledger (id, project_id, job_id, entry_type, amount, unit, note, created_at)
                    VALUES ($id, $pid, $jid, $et, $amt, $unit, $note, $ca);
                    """;
                ins.Parameters.AddWithValue("$id", reserveEntry.Id);
                ins.Parameters.AddWithValue("$pid", reserveEntry.ProjectId);
                ins.Parameters.AddWithValue("$jid", (object?)reserveEntry.JobId ?? DBNull.Value);
                ins.Parameters.AddWithValue("$et", reserveEntry.EntryType.ToString());
                ins.Parameters.AddWithValue("$amt", (double)reserveEntry.Amount);
                ins.Parameters.AddWithValue("$unit", reserveEntry.Unit);
                ins.Parameters.AddWithValue("$note", reserveEntry.Note);
                ins.Parameters.AddWithValue("$ca", reserveEntry.CreatedAt.ToString("O"));
                await ins.ExecuteNonQueryAsync(ct);
            }

            await using (var commitCmd = conn.CreateCommand())
            {
                commitCmd.CommandText = "COMMIT;";
                await commitCmd.ExecuteNonQueryAsync(ct);
            }

            return (true, null);
        }
        catch
        {
            await using var rb = conn.CreateCommand();
            rb.CommandText = "ROLLBACK;";
            await rb.ExecuteNonQueryAsync(CancellationToken.None);
            throw;
        }
    }

    public async Task AppendLedgerEntryAsync(BudgetLedgerEntry entry, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO budget_ledger (id, project_id, job_id, entry_type, amount, unit, note, created_at)
            VALUES ($id, $pid, $jid, $et, $amt, $unit, $note, $ca);
            """;
        cmd.Parameters.AddWithValue("$id", entry.Id);
        cmd.Parameters.AddWithValue("$pid", entry.ProjectId);
        cmd.Parameters.AddWithValue("$jid", (object?)entry.JobId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$et", entry.EntryType.ToString());
        cmd.Parameters.AddWithValue("$amt", (double)entry.Amount);
        cmd.Parameters.AddWithValue("$unit", entry.Unit);
        cmd.Parameters.AddWithValue("$note", entry.Note);
        cmd.Parameters.AddWithValue("$ca", entry.CreatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<VideoJob>> ListJobsAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, project_id, provider_id, model_id, account_id, origin_type, status,
                   idempotency_key, request_fingerprint, prompt, input_image_path, params_json,
                   provider_job_id, estimated_cost, actual_cost, cost_unit, error_category,
                   error_message, asset_id, created_at, updated_at
            FROM jobs WHERE project_id = $pid ORDER BY created_at DESC;
            """;
        cmd.Parameters.AddWithValue("$pid", projectId);
        var list = new List<VideoJob>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadJob(r));
        }

        return list;
    }

    public async Task<IReadOnlyList<VideoJob>> ListPendingJobsAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, project_id, provider_id, model_id, account_id, origin_type, status,
                   idempotency_key, request_fingerprint, prompt, input_image_path, params_json,
                   provider_job_id, estimated_cost, actual_cost, cost_unit, error_category,
                   error_message, asset_id, created_at, updated_at
            FROM jobs
            WHERE status IN ('Queued', 'Running', 'Retrying', 'Recovering')
            ORDER BY created_at ASC;
            """;
        var list = new List<VideoJob>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadJob(r));
        }

        return list;
    }

    public async Task<VideoJob?> GetJobAsync(string jobId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT id, project_id, provider_id, model_id, account_id, origin_type, status,
                   idempotency_key, request_fingerprint, prompt, input_image_path, params_json,
                   provider_job_id, estimated_cost, actual_cost, cost_unit, error_category,
                   error_message, asset_id, created_at, updated_at
            FROM jobs WHERE id = $id;
            """;
        cmd.Parameters.AddWithValue("$id", jobId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadJob(r) : null;
    }

    public async Task SaveJobAsync(VideoJob job, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO jobs (
                id, project_id, provider_id, model_id, account_id, origin_type, status,
                idempotency_key, request_fingerprint, prompt, input_image_path, params_json,
                provider_job_id, estimated_cost, actual_cost, cost_unit, error_category,
                error_message, asset_id, created_at, updated_at)
            VALUES ($id, $pid, $prov, $mod, $acc, $orig, $st, $ik, $fp, $pr, $img, $par, $pjid, $ec, $ac, $cu, $ecat, $emsg, $aid, $ca, $ua)
            ON CONFLICT(id) DO UPDATE SET
                status = excluded.status,
                provider_job_id = excluded.provider_job_id,
                estimated_cost = excluded.estimated_cost,
                actual_cost = excluded.actual_cost,
                cost_unit = excluded.cost_unit,
                error_category = excluded.error_category,
                error_message = excluded.error_message,
                asset_id = excluded.asset_id,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", job.Id);
        cmd.Parameters.AddWithValue("$pid", job.ProjectId);
        cmd.Parameters.AddWithValue("$prov", job.ProviderId);
        cmd.Parameters.AddWithValue("$mod", job.ModelId);
        cmd.Parameters.AddWithValue("$acc", (object?)job.AccountId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$orig", job.OriginType.ToString());
        cmd.Parameters.AddWithValue("$st", job.Status.ToString());
        cmd.Parameters.AddWithValue("$ik", job.IdempotencyKey);
        cmd.Parameters.AddWithValue("$fp", job.RequestFingerprint);
        cmd.Parameters.AddWithValue("$pr", job.Prompt);
        cmd.Parameters.AddWithValue("$img", (object?)job.InputImagePath ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$par", job.ParamsJson);
        cmd.Parameters.AddWithValue("$pjid", (object?)job.ProviderJobId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ec", job.EstimatedCost is null ? DBNull.Value : (double)job.EstimatedCost.Value);
        cmd.Parameters.AddWithValue("$ac", job.ActualCost is null ? DBNull.Value : (double)job.ActualCost.Value);
        cmd.Parameters.AddWithValue("$cu", job.CostUnit);
        cmd.Parameters.AddWithValue("$ecat", job.ErrorCategory.ToString());
        cmd.Parameters.AddWithValue("$emsg", (object?)job.ErrorMessage ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$aid", (object?)job.AssetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$ca", job.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$ua", job.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<AssetRecord>> ListAssetsAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, project_id, job_id, origin_type, relative_path, full_path, sha256, size_bytes, mime_type, metadata_json, created_at FROM assets WHERE project_id = $pid ORDER BY created_at DESC;";
        cmd.Parameters.AddWithValue("$pid", projectId);
        var list = new List<AssetRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(ReadAsset(r));
        }

        return list;
    }

    public async Task<AssetRecord?> GetAssetAsync(string assetId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT id, project_id, job_id, origin_type, relative_path, full_path, sha256, size_bytes, mime_type, metadata_json, created_at FROM assets WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", assetId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? ReadAsset(r) : null;
    }

    public async Task SaveAssetAsync(AssetRecord asset, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO assets (id, project_id, job_id, origin_type, relative_path, full_path, sha256, size_bytes, mime_type, metadata_json, created_at)
            VALUES ($id, $pid, $jid, $orig, $rp, $fp, $sha, $sz, $mt, $mj, $ca)
            ON CONFLICT(id) DO UPDATE SET
                relative_path = excluded.relative_path,
                full_path = excluded.full_path,
                size_bytes = excluded.size_bytes;
            """;
        cmd.Parameters.AddWithValue("$id", asset.Id);
        cmd.Parameters.AddWithValue("$pid", asset.ProjectId);
        cmd.Parameters.AddWithValue("$jid", (object?)asset.JobId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$orig", asset.OriginType.ToString());
        cmd.Parameters.AddWithValue("$rp", asset.RelativePath);
        cmd.Parameters.AddWithValue("$fp", asset.FullPath);
        cmd.Parameters.AddWithValue("$sha", asset.Sha256);
        cmd.Parameters.AddWithValue("$sz", asset.SizeBytes);
        cmd.Parameters.AddWithValue("$mt", asset.MimeType);
        cmd.Parameters.AddWithValue("$mj", asset.MetadataJson);
        cmd.Parameters.AddWithValue("$ca", asset.CreatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveCheckpointAsync(CheckpointRecord checkpoint, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO checkpoints (id, project_id, job_id, step, payload_json, created_at)
            VALUES ($id, $pid, $jid, $step, $pj, $ca);
            """;
        cmd.Parameters.AddWithValue("$id", checkpoint.Id);
        cmd.Parameters.AddWithValue("$pid", checkpoint.ProjectId);
        cmd.Parameters.AddWithValue("$jid", checkpoint.JobId);
        cmd.Parameters.AddWithValue("$step", checkpoint.Step);
        cmd.Parameters.AddWithValue("$pj", checkpoint.PayloadJson);
        cmd.Parameters.AddWithValue("$ca", checkpoint.CreatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task SaveDiscoveredModelsAsync(
        string accountId,
        IReadOnlyList<DiscoveredModelRecord> models,
        CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct);
        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM account_discovered_models WHERE account_id = $aid;";
            del.Parameters.AddWithValue("$aid", accountId);
            await del.ExecuteNonQueryAsync(ct);
        }

        foreach (var m in models)
        {
            await using var ins = conn.CreateCommand();
            ins.Transaction = tx;
            ins.CommandText = """
                INSERT INTO account_discovered_models (
                    account_id, provider_id, model_id, display_name, supported_methods_json,
                    input_token_limit, output_token_limit, is_catalog_match, is_adapter_supported,
                    is_deprecated, entitled_for_use, effective_status, discovered_at)
                VALUES ($aid, $pid, $mid, $dn, $sm, $itl, $otl, $icm, $ias, $idp, $ent, $st, $da);
                """;
            ins.Parameters.AddWithValue("$aid", accountId);
            ins.Parameters.AddWithValue("$pid", m.ProviderId);
            ins.Parameters.AddWithValue("$mid", m.ModelId);
            ins.Parameters.AddWithValue("$dn", m.DisplayName);
            ins.Parameters.AddWithValue("$sm", JsonSerializer.Serialize(m.SupportedMethods));
            ins.Parameters.AddWithValue("$itl", m.InputTokenLimit);
            ins.Parameters.AddWithValue("$otl", m.OutputTokenLimit);
            ins.Parameters.AddWithValue("$icm", m.IsCatalogMatch ? 1 : 0);
            ins.Parameters.AddWithValue("$ias", m.IsAdapterSupported ? 1 : 0);
            ins.Parameters.AddWithValue("$idp", m.IsDeprecated ? 1 : 0);
            ins.Parameters.AddWithValue("$ent", m.EntitledForUse is null ? DBNull.Value : (m.EntitledForUse.Value ? 1 : 0));
            ins.Parameters.AddWithValue("$st", m.EffectiveStatus.ToString());
            ins.Parameters.AddWithValue("$da", m.DiscoveredAt.ToString("O"));
            await ins.ExecuteNonQueryAsync(ct);
        }

        await tx.CommitAsync(ct);
    }

    public async Task<IReadOnlyList<DiscoveredModelRecord>> ListDiscoveredModelsAsync(string? accountId = null, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(accountId)
            ? "SELECT account_id, provider_id, model_id, display_name, supported_methods_json, input_token_limit, output_token_limit, is_catalog_match, is_adapter_supported, is_deprecated, entitled_for_use, effective_status, discovered_at FROM account_discovered_models ORDER BY account_id, model_id;"
            : "SELECT account_id, provider_id, model_id, display_name, supported_methods_json, input_token_limit, output_token_limit, is_catalog_match, is_adapter_supported, is_deprecated, entitled_for_use, effective_status, discovered_at FROM account_discovered_models WHERE account_id = $aid ORDER BY model_id;";
        if (!string.IsNullOrWhiteSpace(accountId))
        {
            cmd.Parameters.AddWithValue("$aid", accountId);
        }

        var list = new List<DiscoveredModelRecord>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new DiscoveredModelRecord(
                AccountId: r.GetString(0),
                ProviderId: r.GetString(1),
                ModelId: r.GetString(2),
                DisplayName: r.GetString(3),
                SupportedMethods: JsonSerializer.Deserialize<List<string>>(r.GetString(4)) ?? [],
                InputTokenLimit: r.GetInt32(5),
                OutputTokenLimit: r.GetInt32(6),
                IsCatalogMatch: r.GetInt32(7) == 1,
                IsAdapterSupported: r.GetInt32(8) == 1,
                IsDeprecated: r.GetInt32(9) == 1,
                EntitledForUse: r.IsDBNull(10) ? null : r.GetInt32(10) == 1,
                EffectiveStatus: Enum.TryParse<ModelRuntimeStatus>(r.GetString(11), true, out var st) ? st : ModelRuntimeStatus.Discovered,
                DiscoveredAt: DateTimeOffset.Parse(r.GetString(12), CultureInfo.InvariantCulture)));
        }

        return list;
    }

    private static Project ReadProject(SqliteDataReader r) => new(
        Id: r.GetString(0),
        Name: r.GetString(1),
        Description: r.GetString(2),
        DefaultProviderId: r.IsDBNull(3) ? null : r.GetString(3),
        DefaultAccountId: r.IsDBNull(4) ? null : r.GetString(4),
        CreatedAt: DateTimeOffset.Parse(r.GetString(5), CultureInfo.InvariantCulture),
        UpdatedAt: DateTimeOffset.Parse(r.GetString(6), CultureInfo.InvariantCulture));

    private static AccountReference ReadAccount(SqliteDataReader r) => new(
        Id: r.GetString(0),
        ProviderId: r.GetString(1),
        Label: r.GetString(2),
        AuthType: r.GetString(3),
        SecretRef: r.GetString(4),
        Status: Enum.Parse<AccountStatus>(r.GetString(5), true),
        ScopeNote: r.GetString(6),
        CreatedAt: DateTimeOffset.Parse(r.GetString(7), CultureInfo.InvariantCulture),
        UpdatedAt: DateTimeOffset.Parse(r.GetString(8), CultureInfo.InvariantCulture),
        ChannelType: Enum.TryParse<GoogleAccessChannel>(r.GetString(9), true, out var ct) ? ct : GoogleAccessChannel.OtherProvider,
        ExternalProjectId: r.IsDBNull(10) ? null : r.GetString(10),
        LastSyncedAt: r.IsDBNull(11) ? null : DateTimeOffset.Parse(r.GetString(11), CultureInfo.InvariantCulture));

    private static VideoJob ReadJob(SqliteDataReader r) => new(
        Id: r.GetString(0),
        ProjectId: r.GetString(1),
        ProviderId: r.GetString(2),
        ModelId: r.GetString(3),
        AccountId: r.IsDBNull(4) ? null : r.GetString(4),
        OriginType: Enum.Parse<OriginType>(r.GetString(5), true),
        Status: Enum.Parse<JobStatus>(r.GetString(6), true),
        IdempotencyKey: r.GetString(7),
        RequestFingerprint: r.GetString(8),
        Prompt: r.GetString(9),
        InputImagePath: r.IsDBNull(10) ? null : r.GetString(10),
        ParamsJson: r.GetString(11),
        ProviderJobId: r.IsDBNull(12) ? null : r.GetString(12),
        EstimatedCost: r.IsDBNull(13) ? null : Convert.ToDecimal(r.GetDouble(13), CultureInfo.InvariantCulture),
        ActualCost: r.IsDBNull(14) ? null : Convert.ToDecimal(r.GetDouble(14), CultureInfo.InvariantCulture),
        CostUnit: r.GetString(15),
        ErrorCategory: Enum.Parse<ErrorCategory>(r.GetString(16), true),
        ErrorMessage: r.IsDBNull(17) ? null : r.GetString(17),
        AssetId: r.IsDBNull(18) ? null : r.GetString(18),
        CreatedAt: DateTimeOffset.Parse(r.GetString(19), CultureInfo.InvariantCulture),
        UpdatedAt: DateTimeOffset.Parse(r.GetString(20), CultureInfo.InvariantCulture));

    private static AssetRecord ReadAsset(SqliteDataReader r) => new(
        Id: r.GetString(0),
        ProjectId: r.GetString(1),
        JobId: r.IsDBNull(2) ? null : r.GetString(2),
        OriginType: Enum.Parse<OriginType>(r.GetString(3), true),
        RelativePath: r.GetString(4),
        FullPath: r.GetString(5),
        Sha256: r.GetString(6),
        SizeBytes: r.GetInt64(7),
        MimeType: r.GetString(8),
        MetadataJson: r.GetString(9),
        CreatedAt: DateTimeOffset.Parse(r.GetString(10), CultureInfo.InvariantCulture));

    public async Task<IReadOnlyList<ProductionTemplate>> ListTemplatesAsync(CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM production_templates ORDER BY is_built_in DESC, updated_at DESC;";
        var list = new List<ProductionTemplate>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var item = JsonSerializer.Deserialize<ProductionTemplate>(r.GetString(0));
            if (item is not null)
            {
                list.Add(item);
            }
        }

        return list;
    }

    public async Task<ProductionTemplate?> GetTemplateAsync(string templateId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM production_templates WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", templateId);
        var json = await cmd.ExecuteScalarAsync(ct) as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ProductionTemplate>(json);
    }

    public async Task SaveTemplateAsync(ProductionTemplate template, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO production_templates (id, name, is_built_in, payload_json, updated_at)
            VALUES ($id, $name, $bi, $pj, $ua)
            ON CONFLICT(id) DO UPDATE SET
                name = excluded.name,
                is_built_in = excluded.is_built_in,
                payload_json = excluded.payload_json,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", template.Id);
        cmd.Parameters.AddWithValue("$name", template.Name);
        cmd.Parameters.AddWithValue("$bi", template.IsBuiltIn ? 1 : 0);
        cmd.Parameters.AddWithValue("$pj", JsonSerializer.Serialize(template));
        cmd.Parameters.AddWithValue("$ua", template.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task DeleteTemplateAsync(string templateId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM production_templates WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", templateId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<ProductionWorkflowRun?> GetLatestWorkflowRunAsync(string projectId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM production_workflow_runs WHERE project_id = $pid ORDER BY updated_at DESC LIMIT 1;";
        cmd.Parameters.AddWithValue("$pid", projectId);
        var json = await cmd.ExecuteScalarAsync(ct) as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ProductionWorkflowRun>(json);
    }

    public async Task<ProductionWorkflowRun?> GetWorkflowRunAsync(string runId, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload_json FROM production_workflow_runs WHERE id = $id;";
        cmd.Parameters.AddWithValue("$id", runId);
        var json = await cmd.ExecuteScalarAsync(ct) as string;
        return string.IsNullOrWhiteSpace(json) ? null : JsonSerializer.Deserialize<ProductionWorkflowRun>(json);
    }

    public async Task SaveWorkflowRunAsync(ProductionWorkflowRun run, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO production_workflow_runs (id, project_id, mode, current_stage, payload_json, created_at, updated_at)
            VALUES ($id, $pid, $mode, $cs, $pj, $ca, $ua)
            ON CONFLICT(id) DO UPDATE SET
                mode = excluded.mode,
                current_stage = excluded.current_stage,
                payload_json = excluded.payload_json,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$id", run.Id);
        cmd.Parameters.AddWithValue("$pid", run.ProjectId);
        cmd.Parameters.AddWithValue("$mode", run.Mode.ToString());
        cmd.Parameters.AddWithValue("$cs", run.CurrentStage.ToString());
        cmd.Parameters.AddWithValue("$pj", JsonSerializer.Serialize(run));
        cmd.Parameters.AddWithValue("$ca", run.CreatedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$ua", run.UpdatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<AiCacheEntry?> GetAiCacheAsync(string cacheKey, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT cache_key, task_type, provider_id, model_id, asset_id, payload_json, prompt_tokens, output_tokens, created_at
            FROM ai_response_cache WHERE cache_key = $k;
            """;
        cmd.Parameters.AddWithValue("$k", cacheKey);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct))
        {
            return null;
        }

        return new AiCacheEntry(
            CacheKey: r.GetString(0),
            TaskType: r.GetString(1),
            ProviderId: r.GetString(2),
            ModelId: r.GetString(3),
            AssetId: r.IsDBNull(4) ? null : r.GetString(4),
            PayloadJson: r.IsDBNull(5) ? null : r.GetString(5),
            PromptTokens: r.GetInt32(6),
            OutputTokens: r.GetInt32(7),
            CreatedAt: DateTimeOffset.Parse(r.GetString(8), CultureInfo.InvariantCulture));
    }

    public async Task SaveAiCacheAsync(AiCacheEntry entry, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO ai_response_cache (cache_key, task_type, provider_id, model_id, asset_id, payload_json, prompt_tokens, output_tokens, created_at)
            VALUES ($k, $tt, $pid, $mid, $aid, $pj, $pt, $ot, $ca)
            ON CONFLICT(cache_key) DO UPDATE SET
                asset_id = excluded.asset_id,
                payload_json = excluded.payload_json,
                prompt_tokens = excluded.prompt_tokens,
                output_tokens = excluded.output_tokens,
                created_at = excluded.created_at;
            """;
        cmd.Parameters.AddWithValue("$k", entry.CacheKey);
        cmd.Parameters.AddWithValue("$tt", entry.TaskType);
        cmd.Parameters.AddWithValue("$pid", entry.ProviderId);
        cmd.Parameters.AddWithValue("$mid", entry.ModelId);
        cmd.Parameters.AddWithValue("$aid", (object?)entry.AssetId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pj", (object?)entry.PayloadJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$pt", entry.PromptTokens);
        cmd.Parameters.AddWithValue("$ot", entry.OutputTokens);
        cmd.Parameters.AddWithValue("$ca", entry.CreatedAt.ToString("O"));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task IncrementUsageStatAsync(
        string providerId,
        string modelId,
        string accountId,
        int requestCount,
        int cacheHitCount,
        int failureCount,
        long promptTokens,
        long outputTokens,
        CancellationToken ct = default)
    {
        var day = DateTimeOffset.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var now = DateTimeOffset.UtcNow.ToString("O");
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO provider_usage_stats (provider_id, model_id, account_id, usage_date_utc, request_count, cache_hit_count, failure_count, prompt_tokens, output_tokens, updated_at)
            VALUES ($pid, $mid, $aid, $day, $req, $hit, $fail, $pt, $ot, $ua)
            ON CONFLICT(provider_id, model_id, account_id, usage_date_utc) DO UPDATE SET
                request_count = provider_usage_stats.request_count + excluded.request_count,
                cache_hit_count = provider_usage_stats.cache_hit_count + excluded.cache_hit_count,
                failure_count = provider_usage_stats.failure_count + excluded.failure_count,
                prompt_tokens = provider_usage_stats.prompt_tokens + excluded.prompt_tokens,
                output_tokens = provider_usage_stats.output_tokens + excluded.output_tokens,
                updated_at = excluded.updated_at;
            """;
        cmd.Parameters.AddWithValue("$pid", providerId);
        cmd.Parameters.AddWithValue("$mid", modelId);
        cmd.Parameters.AddWithValue("$aid", accountId);
        cmd.Parameters.AddWithValue("$day", day);
        cmd.Parameters.AddWithValue("$req", requestCount);
        cmd.Parameters.AddWithValue("$hit", cacheHitCount);
        cmd.Parameters.AddWithValue("$fail", failureCount);
        cmd.Parameters.AddWithValue("$pt", promptTokens);
        cmd.Parameters.AddWithValue("$ot", outputTokens);
        cmd.Parameters.AddWithValue("$ua", now);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<ProviderUsageStat>> ListUsageStatsAsync(string? usageDateUtc = null, CancellationToken ct = default)
    {
        await using var conn = await OpenAsync(ct);
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(usageDateUtc)
            ? "SELECT provider_id, model_id, account_id, usage_date_utc, request_count, cache_hit_count, failure_count, prompt_tokens, output_tokens, updated_at FROM provider_usage_stats ORDER BY updated_at DESC;"
            : "SELECT provider_id, model_id, account_id, usage_date_utc, request_count, cache_hit_count, failure_count, prompt_tokens, output_tokens, updated_at FROM provider_usage_stats WHERE usage_date_utc = $day ORDER BY updated_at DESC;";
        if (!string.IsNullOrWhiteSpace(usageDateUtc))
        {
            cmd.Parameters.AddWithValue("$day", usageDateUtc);
        }

        var list = new List<ProviderUsageStat>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            list.Add(new ProviderUsageStat(
                r.GetString(0),
                r.GetString(1),
                r.GetString(2),
                r.GetString(3),
                r.GetInt32(4),
                r.GetInt32(5),
                r.GetInt32(6),
                r.GetInt64(7),
                r.GetInt64(8),
                DateTimeOffset.Parse(r.GetString(9), CultureInfo.InvariantCulture)));
        }

        return list;
    }
}
