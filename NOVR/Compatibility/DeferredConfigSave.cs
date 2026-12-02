using System;

namespace NOVR.Compatibility;

// BepInEx rewrites the whole configuration file on every Bind and on every
// changed value. With several hundred settings that costs seconds at startup
// and a file write for each step of a dragged slider. The plugin turns that
// off; this keeps the file current instead: one write shortly after the last
// change, and one when the game closes.
internal sealed class DeferredConfigSave
{
    internal const float DelaySeconds = 1f;
    internal const float MaxRetryDelaySeconds = 30f;
    private readonly Action _save;
    private readonly Action<string> _report;
    private bool _dirty, _failed;
    private float _saveAt;
    private float _lastNow;
    private float _retryDelay;

    internal DeferredConfigSave(Action save, Action<string> report)
    {
        _save = save;
        _report = report;
    }

    internal bool Pending => _dirty;

    // Each change restarts the wait, so a drag saves once after it ends.
    internal void Changed(float now)
    {
        _lastNow = now;
        _dirty = true;
        _retryDelay = 0f;
        _saveAt = now + DelaySeconds;
    }

    internal void Tick(float now)
    {
        _lastNow = now;
        if (_dirty && now >= _saveAt)
            FlushCore(now, always: false);
    }

    // "always" is for closing the game: settings bound for the first time
    // during play (a newly flown aircraft's profile) raise no change event,
    // and should still reach the file.
    internal void Flush(bool always = false) => FlushCore(_lastNow, always);

    private void FlushCore(float now, bool always)
    {
        if (!_dirty && !always)
            return;
        try
        {
            _save();
            _dirty = false;
            _failed = false;
            _retryDelay = 0f;
        }
        catch (Exception error)
        {
            // Keep dirty state so transient sharing violations retry with bounded backoff.
            _dirty = true;
            _retryDelay = _retryDelay <= 0f ? DelaySeconds : Math.Min(_retryDelay * 2f, MaxRetryDelaySeconds);
            _saveAt = now + _retryDelay;
            // Keep playing with the in-memory settings; report the first failure only.
            if (!_failed)
                _report("[NOVR] Could not save settings: " + error.Message);
            _failed = true;
        }
    }
}
