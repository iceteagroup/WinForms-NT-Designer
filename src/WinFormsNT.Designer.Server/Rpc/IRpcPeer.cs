// Copyright (c) WinForms-NT Designer contributors. Licensed under the MIT license.

namespace WinFormsNT.Designer.Server.Rpc;

/// <summary>The client end of a connection: server notifications (text) and frames (binary), in send order.</summary>
public interface IRpcPeer
{
    Task SendTextAsync(string text, CancellationToken cancellationToken);

    Task SendBinaryAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken);
}
