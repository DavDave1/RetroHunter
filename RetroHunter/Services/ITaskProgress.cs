namespace RetroHunter.Services;

public readonly record struct TaskProgressUpdate(
    string? Message = null,
    int? Value = null,
    bool? Indeterminate = null);

public interface ITaskProgressTarget
{
    string StatusMessage { get; set; }
    int ProgressValue { get; set; }
    bool ProgressIndeterminate { get; set; }
}
