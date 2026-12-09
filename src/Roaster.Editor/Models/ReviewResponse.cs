/// <summary>
/// Author: Pritom Purkayasta
//  Copyright (c) Pritom Purkayasta All rights reserved.
//  FREE TO USE TO CONNECT THE WORLD
/// </summary>
namespace Roaster.Editor.Models;

public record ReviewResponse(long Id, long SubmissionId, string? Summary, DateTime CreatedAt, List<ReviewCommentResponse> Comments);
public record ReviewCommentResponse(int LineNumber, string? Comment, string Severity, long? ThreadId, bool IsResolved, string FileName)
{
    // FileName follows tab renames; the API still knows the comment by the name it was reviewed under.
    public string StoredFileName { get; init; } = FileName;
}
public record ThreadReplyResponse(long Id, string? Content, bool IsAiReply, DateTime CreatedAt);
public record ThreadCreatedResponse(long ThreadId, long ReplyId);
