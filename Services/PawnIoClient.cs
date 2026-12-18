using System.Buffers.Binary;
using System.ComponentModel;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Win32.SafeHandles;
using System.Runtime.InteropServices;

namespace PrismOS.Services;

internal sealed class PawnIoClient : IDisposable
{
    private const uint DeviceType = 41394;
    private const uint IoctlLoadBinary = (DeviceType << 16) | (0x821u << 2);
    private const uint IoctlExecuteFunction = (DeviceType << 16) | (0x841u << 2);
    private const string SmbusModuleSha256 = "91F9B4B1C39E3D399CE48477A89D8F6BD3E58A2241064A4DAEC3A1513DFF56E5";

    private readonly SafeFileHandle _device;

    public PawnIoClient(string modulePath)
    {
        var module = File.ReadAllBytes(modulePath);
        VerifySha256(module, SmbusModuleSha256, "PawnIO SMBus module");

        _device = CreateFile(
            @"\\.\PawnIO",
            0x80000000 | 0x40000000,
            0x00000001 | 0x00000002 | 0x00000004,
            IntPtr.Zero,
            3,
            0,
            IntPtr.Zero);
        if (_device.IsInvalid)
        {
            var error = Marshal.GetLastWin32Error();
            _device.Dispose();
            throw new Win32Exception(error, "Não foi possível abrir o dispositivo PawnIO.");
        }

        try
        {
            if (!DeviceIoControl(
                    _device,
                    IoctlLoadBinary,
                    module,
                    (uint)module.Length,
                    null,
                    0,
                    out _,
                    IntPtr.Zero))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Não foi possível carregar o módulo SMBus no PawnIO.");
            }
        }
        catch
        {
            _device.Dispose();
            throw;
        }
    }

    public ulong[] Execute(string functionName, IReadOnlyList<ulong> input, int outputCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(functionName);
        ArgumentNullException.ThrowIfNull(input);
        if (outputCount < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(outputCount));
        }

        var functionNameBytes = Encoding.ASCII.GetBytes(functionName);
        if (functionNameBytes.Length >= 31 || functionNameBytes.Any(value => value > 0x7f))
        {
            throw new ArgumentException("PawnIO function names must be shorter than 31 ASCII characters.", nameof(functionName));
        }

        var request = new byte[32 + input.Count * sizeof(ulong)];
        functionNameBytes.CopyTo(request, 0);
        for (var index = 0; index < input.Count; index++)
        {
            BinaryPrimitives.WriteUInt64LittleEndian(
                request.AsSpan(32 + index * sizeof(ulong), sizeof(ulong)),
                input[index]);
        }

        var response = outputCount == 0 ? null : new byte[outputCount * sizeof(ulong)];
        if (!DeviceIoControl(
                _device,
                IoctlExecuteFunction,
                request,
                (uint)request.Length,
                response,
                (uint)(response?.Length ?? 0),
                out var bytesReturned,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), $"PawnIO falhou ao executar '{functionName}'.");
        }

        if (bytesReturned != (uint)(response?.Length ?? 0))
        {
            throw new InvalidDataException($"PawnIO retornou um tamanho inesperado para '{functionName}'.");
        }

        var values = new ulong[outputCount];
        for (var index = 0; index < values.Length; index++)
        {
            values[index] = BinaryPrimitives.ReadUInt64LittleEndian(
                response!.AsSpan(index * sizeof(ulong), sizeof(ulong)));
        }
        return values;
    }

    public void Dispose() => _device.Dispose();

    private static void VerifySha256(byte[] data, string expected, string description)
    {
        var actual = Convert.ToHexString(SHA256.HashData(data));
        if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException($"{description} não corresponde à versão verificada.");
        }
    }

    [DllImport("kernel32.dll", EntryPoint = "CreateFileW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string fileName,
        uint desiredAccess,
        uint shareMode,
        IntPtr securityAttributes,
        uint creationDisposition,
        uint flagsAndAttributes,
        IntPtr templateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeviceIoControl(
        SafeFileHandle device,
        uint controlCode,
        byte[]? inputBuffer,
        uint inputBufferSize,
        byte[]? outputBuffer,
        uint outputBufferSize,
        out uint bytesReturned,
        IntPtr overlapped);
}
