namespace NoPlate.Api.Models;

public enum UserRole { Admin, Security }

public enum MovementDirection { Entry, Exit }

public enum CameraStatus { Online, Offline }

public enum CameraConnType { RtspStream, Onvif, HttpsPush }

/// <summary>Did the plate reader produce a usable plate number for this capture?</summary>
public enum RecognitionState { Recognized, Unrecognized }

/// <summary>What the server did with a capture.</summary>
public enum ScanOutcome
{
    EntryRecorded,
    ExitRecorded,
    /// <summary>Same plate + same direction repeated inside the repeat window; ignored.</summary>
    DuplicateIgnored,
    /// <summary>Exit camera saw a vehicle that is not recorded as inside; saved for review.</summary>
    UnmatchedExit,
    /// <summary>Entry camera saw a vehicle already recorded as inside; saved for review.</summary>
    AlreadyInside,
    /// <summary>Plate unreadable or below the confidence threshold; waits for a guard to identify it.</summary>
    NeedsIdentification,
    ManualEntry,
    ManualExit
}

public enum ReviewStatus { Pending, Resolved, Dismissed }

public enum SessionStatus { StillInside, Completed, NeedsReview, ManualEntry }
