using System.Security.Cryptography;
using System.Text;

namespace Janus.Edge.Simulated;

/// <summary>
/// Clés maîtres du SAM logiciel. <b>Simulation et tests uniquement</b> : distinctes des futures clés
/// de production, qui ne quitteront jamais un SAM matériel (DT §10.2).
/// </summary>
public sealed class SimulationKeySet
{
    private readonly byte[] _authMasterKey;
    private readonly byte[] _macMasterKey;

    private SimulationKeySet(byte[] authMasterKey, byte[] macMasterKey, byte keyVersion)
    {
        _authMasterKey = authMasterKey;
        _macMasterKey = macMasterKey;
        KeyVersion = keyVersion;
    }

    /// <summary>
    /// Jeu de test reproductible, dérivé publiquement de libellés fixes : il n'a aucune valeur secrète
    /// et une carte personnalisée avec lui doit être refusée en production.
    /// </summary>
    public static SimulationKeySet Test { get; } = new(
        Derive("JANUS-SIMULATION-ONLY/AUTH-MASTER/v1"),
        Derive("JANUS-SIMULATION-ONLY/TMAC-MASTER/v1"),
        keyVersion: 0x01);

    /// <summary>Jeu aléatoire, par exemple pour simuler le SAM d'un autre émetteur (carte clonée).</summary>
    public static SimulationKeySet CreateRandom(byte keyVersion = 0x01) =>
        new(RandomNumberGenerator.GetBytes(16), RandomNumberGenerator.GetBytes(16), keyVersion);

    /// <summary>Version des clés.</summary>
    public byte KeyVersion { get; }

    /// <summary>Clé maître d'authentification (copie).</summary>
    public byte[] AuthMasterKey() => (byte[])_authMasterKey.Clone();

    /// <summary>Clé maître de sceau de transaction (copie).</summary>
    public byte[] MacMasterKey() => (byte[])_macMasterKey.Clone();

    private static byte[] Derive(string label) => SHA256.HashData(Encoding.UTF8.GetBytes(label))[..16];
}
