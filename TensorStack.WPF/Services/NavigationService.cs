// Copyright (c) Adam Clark. All rights reserved.
// Licensed under the Apache 2.0 License.
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TensorStack.WPF.Controls;

namespace TensorStack.WPF.Services
{
    public class NavigationService
    {
        private const int MaxHistory = 50;

        private ViewContainer _host;
        private List<IViewControl> _views;
        private IServiceProvider _serviceProvider;
        private readonly List<int> _backHistory = new List<int>();
        private readonly List<int> _forwardHistory = new List<int>();
        private bool _isNavigatingHistory;

        public NavigationService(IServiceProvider serviceProvider)
        {
            _serviceProvider = serviceProvider;
        }

        public IReadOnlyList<IViewControl> Views => _views;
        public IViewControl CurrentView => _host?.Content as IViewControl;
        public bool CanGoBack => _backHistory.Count > 0;
        public bool CanGoForward => _forwardHistory.Count > 0;
        public event EventHandler<int> OnNavigated;

        public Task RegisterAsync(ViewContainer host)
        {
            _host = host;
            _host.JournalOwnership = System.Windows.Navigation.JournalOwnership.OwnsJournal;
            _views = new List<IViewControl>(_serviceProvider.GetServices<IViewControl>());
            return Task.CompletedTask;
        }

        public Task NavigateAsync(int view)
        {
            return NavigateAsync<OpenViewArgs>(view);
        }


        public Task NavigateAsync(Type type)
        {
            return NavigateAsync<OpenViewArgs>(type);
        }


        public async Task NavigateAsync<U>(int view, U openViewArgs = default) where U : OpenViewArgs
        {
            var viewControl = _views.First(x => x.Id == view);
            await HostNavigate(viewControl, openViewArgs);
        }


        public async Task NavigateAsync<U>(Type type, U openViewArgs = default) where U : OpenViewArgs
        {
            var viewControl = _views.First(x => x.GetType() == type);
            await HostNavigate(viewControl, openViewArgs);
        }


        /// <summary>
        /// Navigates back to the previous view, it opens as it was left with no open arguments.
        /// </summary>
        /// <returns><c>true</c> if there was a view to go back to, otherwise <c>false</c>.</returns>
        public Task<bool> GoBackAsync()
        {
            return NavigateHistoryAsync(_backHistory, _forwardHistory);
        }


        /// <summary>
        /// Navigates forward to the view that was left by going back, it opens as it was left with no open arguments.
        /// </summary>
        /// <returns><c>true</c> if there was a view to go forward to, otherwise <c>false</c>.</returns>
        public Task<bool> GoForwardAsync()
        {
            return NavigateHistoryAsync(_forwardHistory, _backHistory);
        }


        /// <summary>
        /// Navigates to the last view of a history, the current view is added to the opposite history.
        /// </summary>
        /// <param name="history">The history to take the view from.</param>
        /// <param name="oppositeHistory">The history the current view is added to.</param>
        /// <returns><c>true</c> if the history had a view, otherwise <c>false</c>.</returns>
        private async Task<bool> NavigateHistoryAsync(List<int> history, List<int> oppositeHistory)
        {
            if (history.Count == 0 || _isNavigatingHistory)
                return false;

            var viewId = history[^1];
            var currentView = CurrentView;
            _isNavigatingHistory = true;
            try
            {
                history.RemoveAt(history.Count - 1);
                if (currentView != null)
                    AddHistory(oppositeHistory, currentView.Id);

                var viewControl = _views.First(x => x.Id == viewId);
                await HostNavigate<OpenViewArgs>(viewControl, default, false);
                return true;
            }
            catch (Exception)
            {
                // The navigation failed, the histories are put back as they were
                if (currentView != null && oppositeHistory.Count > 0)
                    oppositeHistory.RemoveAt(oppositeHistory.Count - 1);

                history.Add(viewId);
                throw;
            }
            finally
            {
                _isNavigatingHistory = false;
            }
        }


        /// <summary>
        /// Adds a view to a history, dropping the oldest entry past the limit.
        /// </summary>
        /// <param name="history">The history.</param>
        /// <param name="viewId">The view identifier.</param>
        private static void AddHistory(List<int> history, int viewId)
        {
            history.Add(viewId);
            if (history.Count > MaxHistory)
                history.RemoveAt(0);
        }


        /// <summary>
        /// Navigates the host to the view.
        /// </summary>
        /// <param name="viewControl">The view control.</param>
        /// <param name="openViewArgs">The open view arguments.</param>
        /// <param name="addHistory">Whether the current view is added to the back history, which clears the forward history.</param>
        private async Task HostNavigate<U>(IViewControl viewControl, U openViewArgs, bool addHistory = true) where U : OpenViewArgs
        {
            if (addHistory && CurrentView != null && CurrentView != viewControl)
            {
                AddHistory(_backHistory, CurrentView.Id);
                _forwardHistory.Clear();
            }

            if (CurrentView != null)
                await CurrentView.CloseAsync();

            _host.Navigate(viewControl);
            _host.RemoveBackEntry();
            await viewControl.OpenAsync(openViewArgs);

            OnNavigated?.Invoke(this, viewControl.Id);
        }
    }
}
