using System.Collections.Immutable;
using Cadoryx.Db;

namespace Cadoryx.Kernel.Abstractions;

/// <summary>One frozen external part source recorded in a document: the source document, its state and the SHA-256 of the exact
/// source file. <paramref name="FileName"/> is the last part of the recorded source path and is only a label.</summary>
public sealed record DocumentExternalSource(DocumentId DocumentId,DocumentStateId StateId,string Sha256,string FileName,int Parts);
/// <summary>What a .cadoryx file declares about itself. Reading it opens no geometry kernel and never follows a link.</summary>
public sealed record DocumentIdentity(DocumentId DocumentId,DocumentStateId StateId,string WriterVersion,
    ImmutableArray<string> Capabilities,ImmutableArray<DocumentExternalSource> ExternalSources);
public interface IDocumentIdentityReader
{
    Task<DocumentIdentity> ReadIdentityAsync(string path,CancellationToken cancellationToken=default);
}
