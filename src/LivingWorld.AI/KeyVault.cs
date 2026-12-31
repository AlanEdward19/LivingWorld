using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;

namespace LivingWorld.AI;

/// <summary>#1458: onde a chave do jogador fica guardada. Nunca num arquivo do jogo, no save, no log nem numa resposta da API.</summary>
public interface IKeyVault
{
    /// <summary>Código curto para a tela: <c>windows</c> (fica guardada) ou <c>memory</c> (vale até fechar o jogo).</summary>
    string Code { get; }

    string? Read();
    void Write(string key);
    void Delete();
}

/// <summary>#1458: o cofre de quem não tem um que o jogo saiba usar sem dependência nova: só na memória do servidor. Fecha o jogo, some.</summary>
public sealed class MemoryKeyVault : IKeyVault
{
    private string? _key;

    public string Code => "memory";
    public string? Read() => Volatile.Read(ref _key);
    public void Write(string key) => Volatile.Write(ref _key, key);
    public void Delete() => Volatile.Write(ref _key, null);
}

/// <summary>#1458: o Gerenciador de Credenciais do Windows (<c>advapi32</c>), cifrado pelo sistema e só da conta do Windows que a gravou.
/// O jogador a vê e apaga também pelo Painel de Controle, em "Credenciais do Windows".</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsKeyVault(string target = WindowsKeyVault.DefaultTarget) : IKeyVault
{
    public const string DefaultTarget = "LivingWorld/claude-api-key";
    private const int Generic = 1, LocalMachine = 2, NotFound = 1168;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Credential
    {
        public int Flags;
        public int Type;
        public string TargetName;
        public string? Comment;
        public System.Runtime.InteropServices.ComTypes.FILETIME LastWritten;
        public int BlobSize;
        public IntPtr Blob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public string? TargetAlias;
        public string? UserName;
    }

    [DllImport("advapi32.dll", EntryPoint = "CredWriteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredWrite(ref Credential credential, int flags);

    [DllImport("advapi32.dll", EntryPoint = "CredReadW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredRead(string target, int type, int flags, out IntPtr credential);

    [DllImport("advapi32.dll", EntryPoint = "CredDeleteW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CredDelete(string target, int type, int flags);

    [DllImport("advapi32.dll")]
    private static extern void CredFree(IntPtr credential);

    public string Code => "windows";

    public string? Read()
    {
        if (!CredRead(target, Generic, 0, out var found))
            return Marshal.GetLastWin32Error() == NotFound ? null : throw Failed("ler");
        try
        {
            var credential = Marshal.PtrToStructure<Credential>(found);
            if (credential.BlobSize == 0) return null;
            var bytes = new byte[credential.BlobSize];
            Marshal.Copy(credential.Blob, bytes, 0, bytes.Length);
            return Encoding.UTF8.GetString(bytes);
        }
        finally { CredFree(found); }
    }

    public void Write(string key)
    {
        byte[] bytes = Encoding.UTF8.GetBytes(key);
        var blob = Marshal.AllocHGlobal(bytes.Length);
        try
        {
            Marshal.Copy(bytes, 0, blob, bytes.Length);
            var credential = new Credential
            {
                Type = Generic,
                TargetName = target,
                Comment = "Living World: chave da API do Claude",
                BlobSize = bytes.Length,
                Blob = blob,
                Persist = LocalMachine,
                UserName = "Living World",
            };
            if (!CredWrite(ref credential, 0)) throw Failed("gravar");
        }
        finally
        {
            Marshal.Copy(new byte[bytes.Length], 0, blob, bytes.Length); // não deixa a chave para trás na memória nativa
            Marshal.FreeHGlobal(blob);
        }
    }

    public void Delete()
    {
        if (!CredDelete(target, Generic, 0) && Marshal.GetLastWin32Error() != NotFound) throw Failed("apagar");
    }

    private static Win32Exception Failed(string what) => new(Marshal.GetLastWin32Error(), $"o cofre do Windows não deixou {what} a chave");
}
