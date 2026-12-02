namespace FileManager.Infrastructure.Repositories;

internal static class WorkTransitions
{
    internal static FileSnapshot? RequestDelete(FileSnapshot file, RequestDeletion command)
    {
        if (file.State is FileLifecycle.Deleted or FileLifecycle.Deleting || !file.References.IsEmpty ||
            file.Work.Any(work => work.LeaseUntil > command.At))
            return null;

        var notBefore = file.Uploads.Where(batch => batch.Direct).Select(batch => batch.ExpiresAt.AddMinutes(1))
            .Append(command.NotBefore).Max();
        var remaining = file.Work.RemoveAll(work => work.Kind == MetadataWorkKind.Cleanup);
        return file with
        {
            State = FileLifecycle.Deleting,
            Work = remaining.Add(new MetadataWork(command.WorkId, MetadataWorkKind.Cleanup, notBefore))
        };
    }

    internal static FileSnapshot? Schedule(FileSnapshot file, ScheduleWork command)
    {
        if (file.State is FileLifecycle.Deleted or FileLifecycle.Deleting ||
            file.Work.Any(work => work.Id == command.WorkId ||
                                  (work.Kind == MetadataWorkKind.Cleanup && command.Kind == work.Kind)))
            return null;

        return file with { Work = file.Work.Add(new MetadataWork(command.WorkId, command.Kind, command.NotBefore)) };
    }

    internal static FileSnapshot? Lease(FileSnapshot file, ClaimWork command)
    {
        var work = file.Work.FirstOrDefault(item => item.Id == command.WorkId);

        if (work is null || work.NotBefore > command.At || work.LeaseUntil > command.At ||
            file.State == FileLifecycle.Deleted)
            return null;

        if (work.Kind == MetadataWorkKind.RetireRepresentation &&
            (work.TargetBlob is not { } target || file.ActiveBlobId == target || file.ThumbnailBlobId == target ||
             file.Work.Any(value => value.Kind == MetadataWorkKind.Scan && value.Id == target && value.LeaseUntil > command.At)))
            return null;

        if (work.Kind == MetadataWorkKind.Scan &&
            file.Work.Any(value => value.Kind == MetadataWorkKind.RetireRepresentation && value.TargetBlob == work.Id))
            return null;

        if (work.Kind == MetadataWorkKind.Cleanup)
        {
            if (file.References.Length > 0 ||
                (file.State == FileLifecycle.Pending && file.Upload.ExpiresAt > command.At) ||
                file.Work.Any(other => other.Id != work.Id && other.LeaseUntil > command.At))
                return null;

            file = file with { State = FileLifecycle.Deleting };
        }
        else if (file.State == FileLifecycle.Deleting)
        {
            return null;
        }

        return file with
        {
            Work = file.Work.Replace(work, work with { LeaseId = command.LeaseId, LeaseUntil = command.LeaseUntil })
        };
    }

    internal static FileSnapshot? Release(FileSnapshot file, ReleaseWork command)
    {
        var work = file.Work.FirstOrDefault(item => item.Id == command.WorkId);

        if (work is null || work.LeaseId != command.LeaseId || work.LeaseUntil is not { } leaseUntil ||
            (leaseUntil <= command.At && (work.Kind != MetadataWorkKind.Optimize || command.Completed)) ||
            file.State == FileLifecycle.Deleted ||
            (file.State == FileLifecycle.Deleting && work.Kind != MetadataWorkKind.Cleanup))
            return null;

        if (!command.Completed)
            return file with { Work = file.Work.Replace(work, work with { LeaseId = null, LeaseUntil = null }) };

        if (work.Kind == MetadataWorkKind.RetireRepresentation)
            return null;

        if (work.Kind == MetadataWorkKind.Scan && file.Versions.Any(blob => blob.Id == work.Id && blob.Scan is not null))
            return null;

        if (work.Kind == MetadataWorkKind.Cleanup)
            return file with { State = FileLifecycle.Deleted, ActiveBlobId = null, ThumbnailBlobId = null, Work = [] };

        return file with { Work = file.Work.Remove(work) };
    }
}