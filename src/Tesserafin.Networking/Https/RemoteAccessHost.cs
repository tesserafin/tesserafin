using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Tesserafin.Common.Configuration;
using Tesserafin.Common.Net;
using Tesserafin.Controller.Extensions;
using Tesserafin.Extensions;
using Tesserafin.Model.Net;
using IConfigurationManager = Tesserafin.Common.Configuration.IConfigurationManager;

namespace Tesserafin.Networking.Https;

/// <summary>
/// Gives the server a certificate as long as devices outside the home may connect, and renews it.
/// </summary>
public sealed class RemoteAccessHost : BackgroundService, IRemoteAccess
{
    private const string AccountFile = "account.pem";
    private const string CertificateFile = "certificate.pem";

    private static readonly Uri _publicAddressService = new("https://api.ipify.org");
    private static readonly TimeSpan _checkInterval = TimeSpan.FromHours(1);
    private static readonly TimeSpan _attemptLimit = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan _firstRetry = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan _longestRetry = TimeSpan.FromHours(6);

    private readonly ILogger<RemoteAccessHost> _logger;
    private readonly IConfigurationManager _configuration;
    private readonly INetworkManager _network;
    private readonly ServerCertificates _certificates;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly TimeProvider _time;
    private readonly Uri _authority;
    private readonly string _folder;
    private readonly SemaphoreSlim _wake = new(0, 1);

    private volatile RemoteAccessInfo _info = new();
    private volatile bool _isRetryWanted;
    private RemoteAccessInfo? _failure;
    private string? _failedName;
    private int _failures;
    private DateTimeOffset _nextAttempt;

    /// <summary>
    /// The certificate authority asked to wait until then.
    /// </summary>
    private DateTimeOffset _refusedUntil;

    /// <summary>
    /// Initializes a new instance of the <see cref="RemoteAccessHost"/> class.
    /// </summary>
    /// <param name="logger">The logger.</param>
    /// <param name="configuration">Has the network settings.</param>
    /// <param name="paths">Tells where to keep the certificate.</param>
    /// <param name="network">Knows the addresses of the server.</param>
    /// <param name="certificates">Shows the certificate to the visitors.</param>
    /// <param name="httpClientFactory">Reaches the certificate authority.</param>
    /// <param name="startup">The configuration given at the start.</param>
    /// <param name="time">The clock.</param>
    public RemoteAccessHost(
        ILogger<RemoteAccessHost> logger,
        IConfigurationManager configuration,
        IApplicationPaths paths,
        INetworkManager network,
        ServerCertificates certificates,
        IHttpClientFactory httpClientFactory,
        IConfiguration startup,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(paths);

        _logger = logger;
        _configuration = configuration;
        _network = network;
        _certificates = certificates;
        _httpClientFactory = httpClientFactory;
        _time = time;
        _authority = startup.GetCertificateAuthority();
        _folder = Path.Combine(paths.DataPath, "https");
    }

    /// <inheritdoc />
    public RemoteAccessInfo GetInfo() => _info;

    /// <inheritdoc />
    public void Retry()
    {
        _isRetryWanted = true;

        // What it says now may no longer be true, and the settings page reads it at once.
        _info = new RemoteAccessInfo { State = RemoteAccessState.Preparing, Port = _configuration.GetNetworkConfiguration().InternalHttpsPort };
        try
        {
            _wake.Release();
        }
        catch (SemaphoreFullException)
        {
            // It is about to look already.
        }
    }

    /// <inheritdoc />
    public override void Dispose()
    {
        _wake.Dispose();
        base.Dispose();
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _configuration.NamedConfigurationUpdated += OnConfigurationUpdated;
        try
        {
            while (true)
            {
                var delay = _checkInterval;
                try
                {
                    delay = await UpdateAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
                {
                    _logger.LogError(ex, "The certificate of the server cannot be read or kept in {Folder}", _folder);
                }

                await _wake.WaitAsync(delay, stoppingToken).ConfigureAwait(false);
            }
        }
        finally
        {
            _configuration.NamedConfigurationUpdated -= OnConfigurationUpdated;
        }
    }

    /// <summary>
    /// Does what the settings ask for.
    /// </summary>
    /// <param name="cancellationToken">Stops it.</param>
    /// <returns>When to look again.</returns>
    internal async Task<TimeSpan> UpdateAsync(CancellationToken cancellationToken)
    {
        var settings = _configuration.GetNetworkConfiguration();
        if (!string.IsNullOrWhiteSpace(settings.CertificatePath))
        {
            UseOwnCertificate(settings);
            return _checkInterval;
        }

        if (!settings.EnableRemoteAccess || settings.KnownProxies.Length > 0)
        {
            _certificates.Use(null);
            _info = new RemoteAccessInfo
            {
                State = settings.EnableRemoteAccess ? RemoteAccessState.ReverseProxy : RemoteAccessState.Off,
                Port = settings.InternalHttpsPort
            };
            return _checkInterval;
        }

        return await UpdateAutomaticCertificateAsync(settings, cancellationToken).ConfigureAwait(false);
    }

    private static string? GetName(X509Certificate2Collection? chain, string? name)
        => chain is not null && name is not null && chain[0].MatchesHostname(name, allowWildcards: false, allowCommonName: false) ? name : null;

    private static string? GetAddress(X509Certificate2Collection? chain)
        => chain?[0].Extensions.OfType<X509SubjectAlternativeNameExtension>().SelectMany(x => x.EnumerateIPAddresses()).FirstOrDefault()?.ToString();

    private static RemoteAccessProblem Explain(AcmeException exception)
        => exception.ErrorType switch
        {
            "connection" => RemoteAccessProblem.Unreachable,
            "unauthorized" or "tls" or "incorrectResponse" => RemoteAccessProblem.AnotherServerAnswers,
            "dns" => RemoteAccessProblem.DomainNotFound,
            "caa" or "rejectedIdentifier" or "unsupportedIdentifier" => RemoteAccessProblem.Refused,
            "rateLimited" => RemoteAccessProblem.TooManyAttempts,
            _ => RemoteAccessProblem.AuthorityUnavailable
        };

    private void OnConfigurationUpdated(object? sender, ConfigurationUpdateEventArgs e)
    {
        if (string.Equals(e.Key, NetworkConfigurationStore.StoreKey, StringComparison.OrdinalIgnoreCase))
        {
            Retry();
        }
    }

    private void UseOwnCertificate(NetworkConfiguration settings)
    {
        var info = new RemoteAccessInfo { State = RemoteAccessState.OwnCertificate, Port = settings.InternalHttpsPort };
        try
        {
            var chain = OwnCertificate.Load(settings)!;
            _certificates.Use(chain);
            info.Expires = chain[0].NotAfter.ToUniversalTime();
        }
        catch (ArgumentException ex)
        {
            _logger.LogError(ex, "HTTPS is off, because of the certificate {CertificateLocation}", settings.CertificatePath);
            _certificates.Use(null);
            info.State = RemoteAccessState.Failed;
            info.Problem = RemoteAccessProblem.CertificateUnreadable;
        }

        _info = info;
    }

    private async Task<TimeSpan> UpdateAutomaticCertificateAsync(NetworkConfiguration settings, CancellationToken cancellationToken)
    {
        var isRetryWanted = _isRetryWanted;
        _isRetryWanted = false;

        // When nobody tells the address of the home, it is most likely still the one of the certificate.
        var chain = LoadCertificate();
        var name = await GetOutsideNameAsync(settings, cancellationToken).ConfigureAwait(false) ?? GetAddress(chain);
        var now = _time.GetUtcNow();
        if (GetName(chain, name) is null || chain![0].NotAfter <= now)
        {
            chain = null;
        }

        _certificates.Use(chain);
        if (chain is not null && now < GetRenewalTime(chain[0]))
        {
            _failures = 0;
            _info = DescribeCertificate(settings, name!, chain[0]);
            return _checkInterval;
        }

        if (name != _failedName)
        {
            _failures = 0;
        }

        var next = _failures > 0 && !isRetryWanted ? _nextAttempt : now;
        next = next > _refusedUntil ? next : _refusedUntil;
        if (next > now && _failure is not null)
        {
            _info = _failure;
            return next - now < _checkInterval ? next - now : _checkInterval;
        }

        var info = chain is null
            ? new RemoteAccessInfo { State = RemoteAccessState.Preparing, Port = settings.InternalHttpsPort }
            : DescribeCertificate(settings, name!, chain[0]);
        _info = info;

        RemoteAccessProblem problem;
        string? detail = null;
        if (_certificates.IsPortInUse)
        {
            problem = RemoteAccessProblem.PortInUse;
        }
        else if (name is null)
        {
            problem = RemoteAccessProblem.NoPublicAddress;
        }
        else
        {
            try
            {
                chain = await OrderCertificateAsync(name, cancellationToken).ConfigureAwait(false);
                _certificates.Use(chain);
                _failures = 0;
                _info = DescribeCertificate(settings, name, chain[0]);
                _logger.LogInformation("The server has a certificate for {Name}, valid until {Expiry}", name.ToSingleLogLine(), chain[0].NotAfter);
                return _checkInterval;
            }
            catch (AcmeException ex)
            {
                problem = Explain(ex);
                detail = ex.Message;
                if (ex.RetryAfter is { } wait)
                {
                    _refusedUntil = _time.GetUtcNow() + wait;
                }
            }
            catch (Exception ex) when (ex is HttpRequestException or SocketException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                problem = RemoteAccessProblem.AuthorityUnavailable;
                detail = ex.Message;
            }

            _logger.LogWarning("The server got no certificate for {Name}: {Problem}. {Detail}", name.ToSingleLogLine(), problem, detail.ToSingleLogLine());
        }

        now = _time.GetUtcNow();
        var retry = _firstRetry * Math.Pow(2, Math.Min(_failures, 10));
        _nextAttempt = now + (retry < _longestRetry ? retry : _longestRetry);
        _nextAttempt = _nextAttempt > _refusedUntil ? _nextAttempt : _refusedUntil;
        _failures++;
        _failedName = name;
        _info = _failure = new RemoteAccessInfo
        {
            State = info.State == RemoteAccessState.Ready ? RemoteAccessState.Ready : RemoteAccessState.Failed,
            Address = info.Address,
            Expires = info.Expires,
            Port = info.Port,
            Problem = problem,
            Detail = detail,
            NextAttempt = _nextAttempt.UtcDateTime
        };
        return _nextAttempt - now < _checkInterval ? _nextAttempt - now : _checkInterval;
    }

    /// <summary>
    /// The last third of its life. An authority may give certificates of six days or of ninety.
    /// </summary>
    private static DateTimeOffset GetRenewalTime(X509Certificate2 certificate)
        => certificate.NotAfter - ((certificate.NotAfter - certificate.NotBefore) / 3);

    private static RemoteAccessInfo DescribeCertificate(NetworkConfiguration settings, string name, X509Certificate2 certificate)
        => new()
        {
            State = RemoteAccessState.Ready,
            Address = new UriBuilder(Uri.UriSchemeHttps, name, -1, settings.BaseUrl).ToString().TrimEnd('/'),
            Port = settings.InternalHttpsPort,
            Expires = certificate.NotAfter.ToUniversalTime()
        };

    /// <summary>
    /// Gets the name of the server outside: its domain, or else its address on the Internet.
    /// </summary>
    private async Task<string?> GetOutsideNameAsync(NetworkConfiguration settings, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrEmpty(settings.Domain))
        {
            return new IdnMapping().GetAscii(settings.Domain);
        }

        if (_network.GetPublicAddress() is { } own)
        {
            return own.ToString();
        }

        // Behind a router, only somebody outside sees the address.
        try
        {
            using var http = _httpClientFactory.CreateClient(NamedClient.Default);
            var answer = await http.GetStringAsync(_publicAddressService, cancellationToken).ConfigureAwait(false);
            return IPAddress.TryParse(answer.Trim(), out var address) ? address.ToString() : null;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            _logger.LogWarning(ex, "The server does not know its address on the Internet");
            return null;
        }
    }

    private async Task<X509Certificate2Collection> OrderCertificateAsync(string name, CancellationToken cancellationToken)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(_attemptLimit);

        using var accountKey = LoadAccountKey();
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        using var http = _httpClientFactory.CreateClient(NamedClient.Default);
        string certificates;
        try
        {
            certificates = await new AcmeClient(http, _authority, accountKey)
                .OrderAsync(name, key, _certificates.ShowProof, limit.Token)
                .ConfigureAwait(false);
        }
        finally
        {
            _certificates.ShowProof(null);
        }

        Keep(CertificateFile, key.ExportPkcs8PrivateKeyPem() + "\n" + certificates);
        return LoadCertificate() ?? throw new AcmeException("The certificate authority gave a certificate that cannot be read.");
    }

    private ECDsa LoadAccountKey()
    {
        var path = Path.Combine(_folder, AccountFile);
        var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        if (File.Exists(path))
        {
            key.ImportFromPem(File.ReadAllText(path));
        }
        else
        {
            Keep(AccountFile, key.ExportPkcs8PrivateKeyPem());
        }

        return key;
    }

    private X509Certificate2Collection? LoadCertificate()
    {
        var path = Path.Combine(_folder, CertificateFile);
        if (!File.Exists(path))
        {
            return null;
        }

        var pem = File.ReadAllText(path);
        try
        {
            var chain = new X509Certificate2Collection();
            chain.ImportFromPem(pem);
            chain[0] = X509Certificate2.CreateFromPem(pem, pem);
            return chain;
        }
        catch (Exception ex) when (ex is CryptographicException or ArgumentException)
        {
            _logger.LogWarning(ex, "The certificate in {Path} cannot be read, the server asks for a new one", path);
            return null;
        }
    }

    private void Keep(string file, string pem)
    {
        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_folder);
        }
        else
        {
            // The keys are for the server alone.
            Directory.CreateDirectory(_folder, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        }

        FileHelper.WriteAtomically(Path.Combine(_folder, file), System.Text.Encoding.ASCII.GetBytes(pem));
    }
}
