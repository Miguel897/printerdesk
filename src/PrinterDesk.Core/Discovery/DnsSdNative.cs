using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace PrinterDesk.Core.Discovery;

/// <summary>
/// DNS-SD (mDNS) browse and resolve through the Windows DNS client (dnsapi.dll, Windows 10 1903+).
/// Windows sends the multicast queries on every interface itself, so no socket or firewall rule is needed.
/// </summary>
internal static partial class DnsSdNative
{
    private const string Lib = "dnsapi.dll";
    private const uint RequestVersion1 = 1;
    private const int RequestPending = 9506; // DNS_REQUEST_PENDING
    private const ushort TypePtr = 12;       // DNS_TYPE_PTR
    private const int FreeRecordList = 1;    // DnsFreeRecordList

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct BrowseRequest
    {
        public uint Version;
        public uint InterfaceIndex;
        public char* QueryName;
        public delegate* unmanaged[Stdcall]<uint, nint, DnsRecord*, void> Callback;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ResolveRequest
    {
        public uint Version;
        public uint InterfaceIndex;
        public char* QueryName;
        public delegate* unmanaged[Stdcall]<uint, nint, ServiceInstance*, void> Callback;
        public nint Context;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Cancel
    {
        public nint Reserved;
    }

    /// <summary>The fixed head of DNS_RECORDW; for a PTR record the data is the target name.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct DnsRecord
    {
        public DnsRecord* Next;
        public char* Name;
        public ushort Type;
        public ushort DataLength;
        public uint Flags;
        public uint Ttl;
        public uint Reserved;
        public char* PtrNameHost;
    }

    [StructLayout(LayoutKind.Sequential)]
    private unsafe struct ServiceInstance
    {
        public char* InstanceName;
        public char* HostName;
        public uint* Ip4Address;
        public void* Ip6Address;
        public ushort Port;
        public ushort Priority;
        public ushort Weight;
        public uint PropertyCount;
        public char** Keys;
        public char** Values;
        public uint InterfaceIndex;
    }

    [LibraryImport(Lib)]
    private static unsafe partial int DnsServiceBrowse(BrowseRequest* request, Cancel* cancel);

    [LibraryImport(Lib)]
    private static unsafe partial int DnsServiceBrowseCancel(Cancel* cancel);

    [LibraryImport(Lib)]
    private static unsafe partial int DnsServiceResolve(ResolveRequest* request, Cancel* cancel);

    [LibraryImport(Lib)]
    private static unsafe partial int DnsServiceResolveCancel(Cancel* cancel);

    [LibraryImport(Lib)]
    private static unsafe partial void DnsServiceFreeInstance(ServiceInstance* instance);

    [LibraryImport(Lib)]
    private static unsafe partial void DnsRecordListFree(DnsRecord* records, int freeType);

    private static int live;

    /// <summary>Queries whose native memory is not freed yet (for tests: 0 once every query has finished).</summary>
    internal static int LiveQueries => Volatile.Read(ref live);

    /// <summary>A resolved service instance: name, host, IPv4 address (if any), port and TXT properties.</summary>
    public sealed record Instance(string Name, string? HostName, System.Net.IPAddress? Address, int Port, IReadOnlyDictionary<string, string> Properties);

    /// <summary>
    /// Native memory and the GC handle of one pending query. Windows may call back until the query is
    /// cancelled (with ERROR_CANCELLED), so the memory is freed only from the final callback.
    /// </summary>
    private sealed class Query<T>
    {
        public readonly Lock Gate = new();
        public readonly List<T> Results = [];
        public readonly TaskCompletionSource Done = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public nint Name;
        public nint Request;
        public nint CancelHandle;
        public GCHandle Self;
        public bool Completed; // set under Gate by the final callback, before Free

        public Query() => Interlocked.Increment(ref live);

        /// <summary>Cancels the query unless its final callback already ran (and freed the cancel handle).</summary>
        public unsafe void CancelIfPending(delegate*<Cancel*, int> cancel)
        {
            lock (Gate)
            {
                if (!Completed)
                    cancel((Cancel*)CancelHandle);
            }
        }

        public void Complete()
        {
            lock (Gate)
                Completed = true;
            Done.TrySetResult();
            Free();
        }

        public void Free()
        {
            Interlocked.Decrement(ref live);
            Marshal.FreeHGlobal(Name);
            Marshal.FreeHGlobal(Request);
            Marshal.FreeHGlobal(CancelHandle);
            Self.Free();
        }
    }

    /// <summary>Instance names (e.g. <c>HP ENVY 6400 [ABC]._uscan._tcp.local</c>) seen during <paramref name="duration"/>.</summary>
    public static async Task<IReadOnlyList<string>> BrowseAsync(string service, TimeSpan duration, CancellationToken ct)
    {
        var query = StartBrowse(service);
        try
        {
            await Task.Delay(duration, ct).ConfigureAwait(false);
        }
        finally
        {
            CancelBrowse(query); // the final callback frees the query
        }

        lock (query.Gate)
            return [.. query.Results.Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Resolves one instance name to host, address, port and TXT properties; null on timeout or error.</summary>
    public static async Task<Instance?> ResolveAsync(string instanceName, TimeSpan timeout, CancellationToken ct)
    {
        var query = StartResolve(instanceName);
        if (query == null)
            return null;

        var delay = Task.Delay(timeout, ct);
        if (await Task.WhenAny(query.Done.Task, delay).ConfigureAwait(false) != query.Done.Task)
            CancelResolve(query); // the final callback frees the query
        ct.ThrowIfCancellationRequested();
        lock (query.Gate)
            return query.Results.FirstOrDefault();
    }

    private static unsafe Query<string> StartBrowse(string service)
    {
        var query = new Query<string>();
        query.Self = GCHandle.Alloc(query);
        query.Name = Marshal.StringToHGlobalUni(service);
        query.Request = Marshal.AllocHGlobal(sizeof(BrowseRequest));
        query.CancelHandle = Marshal.AllocHGlobal(sizeof(Cancel));
        *(BrowseRequest*)query.Request = new BrowseRequest
        {
            Version = RequestVersion1,
            QueryName = (char*)query.Name,
            Callback = &OnBrowse,
            Context = GCHandle.ToIntPtr(query.Self),
        };
        *(Cancel*)query.CancelHandle = default;

        var status = DnsServiceBrowse((BrowseRequest*)query.Request, (Cancel*)query.CancelHandle);
        if (status != RequestPending)
        {
            query.Free();
            throw new InvalidOperationException($"DnsServiceBrowse failed ({status}).");
        }

        return query;
    }

    private static unsafe Query<Instance>? StartResolve(string instanceName)
    {
        var query = new Query<Instance>();
        query.Self = GCHandle.Alloc(query);
        query.Name = Marshal.StringToHGlobalUni(instanceName);
        query.Request = Marshal.AllocHGlobal(sizeof(ResolveRequest));
        query.CancelHandle = Marshal.AllocHGlobal(sizeof(Cancel));
        *(ResolveRequest*)query.Request = new ResolveRequest
        {
            Version = RequestVersion1,
            QueryName = (char*)query.Name,
            Callback = &OnResolve,
            Context = GCHandle.ToIntPtr(query.Self),
        };
        *(Cancel*)query.CancelHandle = default;

        if (DnsServiceResolve((ResolveRequest*)query.Request, (Cancel*)query.CancelHandle) == RequestPending)
            return query;
        query.Free();
        return null;
    }

    private static unsafe void CancelBrowse(Query<string> query) => query.CancelIfPending(&DnsServiceBrowseCancel);

    private static unsafe void CancelResolve(Query<Instance> query) => query.CancelIfPending(&DnsServiceResolveCancel);

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe void OnBrowse(uint status, nint context, DnsRecord* records)
    {
        var query = (Query<string>)GCHandle.FromIntPtr(context).Target!;
        try
        {
            lock (query.Gate)
            {
                for (var r = records; r != null; r = r->Next)
                {
                    if (r->Type == TypePtr && r->PtrNameHost != null)
                        query.Results.Add(new string(r->PtrNameHost));
                }
            }
        }
        finally
        {
            if (records != null)
                DnsRecordListFree(records, FreeRecordList);
        }

        if (status != 0) // ERROR_CANCELLED after DnsServiceBrowseCancel, or a failure: no further calls
            query.Complete();
    }

    [UnmanagedCallersOnly(CallConvs = [typeof(CallConvStdcall)])]
    private static unsafe void OnResolve(uint status, nint context, ServiceInstance* instance)
    {
        var query = (Query<Instance>)GCHandle.FromIntPtr(context).Target!;
        if (instance != null)
        {
            try
            {
                if (status == 0)
                {
                    var properties = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    for (var i = 0; i < instance->PropertyCount; i++)
                    {
                        if (instance->Keys[i] != null)
                            properties[new string(instance->Keys[i])] = instance->Values[i] != null ? new string(instance->Values[i]) : "";
                    }

                    var address = instance->Ip4Address != null ? new System.Net.IPAddress(*instance->Ip4Address) : null;
                    lock (query.Gate)
                    {
                        query.Results.Add(new Instance(
                            new string(instance->InstanceName),
                            instance->HostName != null ? new string(instance->HostName) : null,
                            address,
                            instance->Port,
                            properties));
                    }
                }
            }
            finally
            {
                DnsServiceFreeInstance(instance);
            }
        }

        // A resolve calls back exactly once: with the result, an error, or ERROR_CANCELLED.
        query.Complete();
    }
}
