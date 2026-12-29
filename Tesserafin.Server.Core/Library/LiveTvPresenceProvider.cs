using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Tesserafin.Common.Configuration;
using Tesserafin.Controller.Configuration;
using Tesserafin.Controller.Entities;
using Tesserafin.Controller.Library;
using Tesserafin.Controller.LiveTv;
using Tesserafin.Data;
using Tesserafin.Data.Entities;
using Tesserafin.Data.Enums;
using Tesserafin.Model.Globalization;
using Tesserafin.Model.LiveTv;

namespace Tesserafin.Server.Core.Library
{
    /// <summary>
    /// Which users have Live TV, and the folder it is shown under.
    /// </summary>
    /// <remarks>
    /// The registered <see cref="ILiveTvService"/>s are a <see cref="Lazy{T}"/> because
    /// <c>DefaultLiveTvService</c> takes <c>ILibraryManager</c> in its constructor, and the library queries are
    /// scoped with the user views this class is used for. They are counted on every
    /// <see cref="GetEnabledUsers"/> call.
    /// </remarks>
    internal sealed class LiveTvPresenceProvider : ILiveTvPresenceProvider
    {
        private readonly IUserManager _userManager;
        private readonly IServerConfigurationManager _config;
        private readonly ILocalizationManager _localization;
        private readonly IUserViewFactory _userViewFactory;
        private readonly Lazy<IReadOnlyList<ILiveTvService>> _servicesFactory;

        /// <summary>
        /// Initializes a new instance of the <see cref="LiveTvPresenceProvider"/> class.
        /// </summary>
        /// <param name="userManager">The user manager.</param>
        /// <param name="config">The server configuration manager (tuner host count).</param>
        /// <param name="localization">The localization manager (folder label).</param>
        /// <param name="userViewFactory">Creates the folder.</param>
        /// <param name="servicesFactory">
        /// The registered Live TV service plugins, lazily resolved - <b>must</b> stay
        /// <see cref="Lazy{T}"/>, never a direct <see cref="IEnumerable{ILiveTvService}"/> injection
        /// (see the remarks on the class).
        /// </param>
        public LiveTvPresenceProvider(
            IUserManager userManager,
            IServerConfigurationManager config,
            ILocalizationManager localization,
            IUserViewFactory userViewFactory,
            Lazy<IReadOnlyList<ILiveTvService>> servicesFactory)
        {
            _userManager = userManager;
            _config = config;
            _localization = localization;
            _userViewFactory = userViewFactory;
            _servicesFactory = servicesFactory;
        }

        private IReadOnlyList<ILiveTvService> Services => _servicesFactory.Value;

        /// <inheritdoc />
        public IEnumerable<User> GetEnabledUsers()
        {
            return _userManager.GetUsers().Where(IsLiveTvEnabled);
        }

        /// <inheritdoc />
        public Folder GetLiveTvFolder(CancellationToken cancellationToken)
        {
            var name = _localization.GetServerLocalizedString("HeaderLiveTV");
            return _userViewFactory.GetNamedView(name, CollectionType.livetv, name);
        }

        /// <summary>
        /// Identical to <c>LiveTvManager.IsLiveTvEnabled</c>: the user needs the
        /// <see cref="PermissionKind.EnableLiveTvAccess"/> permission, and either more than one Live
        /// TV service must be registered or at least one tuner host must be configured.
        /// </summary>
        private bool IsLiveTvEnabled(User user)
        {
            return user.HasPermission(PermissionKind.EnableLiveTvAccess)
                && (Services.Count > 1 || _config.GetConfiguration<LiveTvOptions>("livetv").TunerHosts.Length > 0);
        }
    }
}
