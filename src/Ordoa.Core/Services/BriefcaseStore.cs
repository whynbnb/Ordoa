using Ordoa.Core.Util;

namespace Ordoa.Core.Services;

/// <summary>
/// Persists device identity and per-briefcase baselines in the local config
/// directory. This state is deliberately not part of the portable briefcase
/// format; each Ordoa installation (desktop or Android) owns its own copy.
/// </summary>
public sealed class BriefcaseStore
{
    private readonly object _sync = new();
    private readonly string _path;
    private BriefcaseLocalState _state;

    public BriefcaseStore(string? path = null)
    {
        _path = path ?? AppPaths.BriefcaseFile;
        var existed = File.Exists(_path);
        _state = JsonFile.Load<BriefcaseLocalState>(_path) ?? new BriefcaseLocalState();
        if (existed && _state.Version <= 0 && _state.Bindings.Count == 0 && string.IsNullOrEmpty(_state.DeviceId))
            Log.Warn("公文包本地状态文件无法解析，将重新创建");
        NormalizeState();
        if (!existed || string.IsNullOrEmpty(_state.DeviceId))
            Save();
    }

    public string FilePath => _path;

    public string DeviceId
    {
        get
        {
            lock (_sync)
                return _state.DeviceId;
        }
    }

    public string DeviceName
    {
        get
        {
            lock (_sync)
                return _state.DeviceName;
        }
    }

    /// <summary>First 8 lowercase hex characters of the device id, used in conflict names.</summary>
    public string DeviceShortId
    {
        get
        {
            var raw = DeviceId.Replace("-", string.Empty, StringComparison.Ordinal).ToLowerInvariant();
            return raw.Length >= 8 ? raw[..8] : raw.PadRight(8, '0');
        }
    }

    public IReadOnlyList<BriefcaseBinding> GetBindings()
    {
        lock (_sync)
            return _state.Bindings.Select(binding => binding.Clone()).ToList();
    }

    public BriefcaseBinding? Get(string briefcaseId)
    {
        lock (_sync)
        {
            var binding = _state.Bindings.FirstOrDefault(item =>
                string.Equals(item.BriefcaseId, briefcaseId, StringComparison.OrdinalIgnoreCase));
            return binding?.Clone();
        }
    }

    public void Upsert(BriefcaseBinding binding)
    {
        lock (_sync)
        {
            NormalizeBinding(binding);
            var index = _state.Bindings.FindIndex(item =>
                string.Equals(item.BriefcaseId, binding.BriefcaseId, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
                _state.Bindings[index] = binding.Clone();
            else
                _state.Bindings.Add(binding.Clone());
            SaveCore();
        }
    }

    public bool Remove(string briefcaseId)
    {
        lock (_sync)
        {
            var removed = _state.Bindings.RemoveAll(item =>
                string.Equals(item.BriefcaseId, briefcaseId, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed)
                SaveCore();
            return removed;
        }
    }

    public void Save()
    {
        lock (_sync)
            SaveCore();
    }

    private void NormalizeState()
    {
        if (_state.Version <= 0)
            _state.Version = 1;
        if (!Guid.TryParse(_state.DeviceId, out var deviceId))
            deviceId = Guid.NewGuid();
        _state.DeviceId = deviceId.ToString("D");
        _state.DeviceName = string.IsNullOrWhiteSpace(_state.DeviceName)
            ? Environment.MachineName
            : _state.DeviceName;
        _state.Bindings ??= [];
        _state.Bindings = _state.Bindings
            .Where(binding => binding is not null && Guid.TryParse(binding.BriefcaseId, out _))
            .Select(binding =>
            {
                NormalizeBinding(binding);
                return binding;
            })
            .ToList();
    }

    private static void NormalizeBinding(BriefcaseBinding binding)
    {
        if (Guid.TryParse(binding.BriefcaseId, out var id))
            binding.BriefcaseId = id.ToString("D");
        binding.Name ??= string.Empty;
        binding.Briefcase ??= new BriefcaseEndpoint();
        binding.Workspace ??= new BriefcaseEndpoint();
        binding.Briefcase.Kind = string.IsNullOrWhiteSpace(binding.Briefcase.Kind)
            ? BriefcaseSpec.EndpointLocal
            : binding.Briefcase.Kind;
        binding.Workspace.Kind = string.IsNullOrWhiteSpace(binding.Workspace.Kind)
            ? BriefcaseSpec.EndpointLocal
            : binding.Workspace.Kind;
        binding.Files = new Dictionary<string, string>(binding.Files ?? [], StringComparer.Ordinal);
    }

    private void SaveCore()
    {
        try
        {
            _state.Version = 1;
            _state.DeviceName = Environment.MachineName;
            JsonFile.Save(_path, _state);
        }
        catch (Exception ex)
        {
            Log.Error("保存公文包本地状态失败", ex);
        }
    }
}
