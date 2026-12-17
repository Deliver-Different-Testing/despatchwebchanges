/**
 * Toast Service Tests
 *
 * The service is standalone — it mounts its own React root and Mantine provider
 * into `document.body` on first use — so these tests drive the singleton
 * directly rather than rendering a component tree.
 */

import {act, fireEvent, screen, waitFor} from '@testing-library/react';
import {notifications} from '@mantine/notifications';
import {toastService, toastColor} from './toastService';
import {createDfrntTheme, dfrntTheme} from '../theme/dfrntMantineTheme';
import {APPEARANCE_STORAGE_KEY} from '../hooks/useAppearance';

/** The service renders into its own root, so every call needs a flush. */
const show = async (fn: () => void) => {
    await act(async () => {
        fn();
    });
};

describe('toastColor', () => {
    it('maps each toast type onto its DFRNT semantic ramp', () => {
        expect(toastColor('success')).toBe('green');
        expect(toastColor('warning')).toBe('orange');
        expect(toastColor('error')).toBe('red');
        expect(toastColor('info')).toBe('brand');
    });

    it('only returns colours the theme actually defines', () => {
        const themeColors = Object.keys(dfrntTheme.colors ?? {});
        for (const type of ['success', 'warning', 'error', 'info'] as const) {
            expect(themeColors).toContain(toastColor(type));
        }
    });
});

describe('toastService', () => {
    afterEach(async () => {
        await act(async () => {
            notifications.clean();
        });
    });

    describe('mounting', () => {
        it('lazily mounts a single notifications root and reuses it', async () => {
            await show(() => toastService.showToast('First', 'info'));
            await show(() => toastService.showErrorToast('Second'));

            expect(document.querySelectorAll('#mantine-notifications-root')).toHaveLength(1);
        });
    });

    describe('showToast', () => {
        it('displays the message for each type', async () => {
            await show(() => toastService.showSuccessToast('Success message'));
            expect(await screen.findByText('Success message')).toBeInTheDocument();

            await show(() => toastService.showWarningToast('Warning message'));
            expect(await screen.findByText('Warning message')).toBeInTheDocument();

            await show(() => toastService.showErrorToast('Error message'));
            expect(await screen.findByText('Error message')).toBeInTheDocument();

            await show(() => toastService.showInfoToast('Info message'));
            expect(await screen.findByText('Info message')).toBeInTheDocument();
        });

        it('displays a toast shown through the generic type parameter', async () => {
            await show(() => toastService.showToast('Custom message', 'warning'));
            expect(await screen.findByText('Custom message')).toBeInTheDocument();
        });
    });

    describe('action button', () => {
        it('renders the action button, invokes onClick, and dismisses the toast', async () => {
            const onClick = vi.fn();
            await show(() => toastService.showToast('Job sent', 'success', {label: 'Open', onClick}));

            const actionButton = await screen.findByRole('button', {name: 'Open'});

            await act(async () => {
                fireEvent.click(actionButton);
            });

            expect(onClick).toHaveBeenCalledTimes(1);
            await waitFor(() => {
                expect(screen.queryByText('Job sent')).not.toBeInTheDocument();
            });
        });
    });

    describe('persistent action', () => {
        it('stays until dismissed and announces politely', async () => {
            const showSpy = vi.spyOn(notifications, 'show');
            await show(() => toastService.showToast('Chose Alpha', 'success', {label: 'Undo', onClick: vi.fn(), persistent: true}));

            expect(showSpy).toHaveBeenCalledWith(expect.objectContaining({autoClose: false, role: 'status', 'aria-live': 'polite'}));
            expect(await screen.findByRole('button', {name: 'Undo'})).toBeInTheDocument();
            showSpy.mockRestore();
        });

        it('still auto-closes an ordinary action toast', async () => {
            const showSpy = vi.spyOn(notifications, 'show');
            await show(() => toastService.showToast('Job sent', 'success', {label: 'Open', onClick: vi.fn()}));

            expect(showSpy).toHaveBeenCalledWith(expect.objectContaining({autoClose: expect.any(Number)}));
            showSpy.mockRestore();
        });
    });

    describe('showPersistentToast', () => {
        let dismiss: () => void = () => {};

        afterEach(async () => {
            await act(async () => dismiss());
            await waitFor(() => {
                expect(screen.queryByText('A new version is ready.')).not.toBeInTheDocument();
                expect(screen.queryByText('Updating…')).not.toBeInTheDocument();
            });
        });

        it('shows a titled toast that stays until its action is used', async () => {
            await show(() => {
                dismiss = toastService.showPersistentToast(
                    'A new version is ready.',
                    {label: 'Update now', onClick: vi.fn()},
                    {title: 'Update available'},
                );
            });

            expect(await screen.findByText('Update available')).toBeInTheDocument();
            expect(screen.getByText('A new version is ready.')).toBeInTheDocument();
            expect(screen.getByRole('button', {name: 'Update now'})).toBeInTheDocument();
        });

        it('turns into a busy toast when the action has a busy label', async () => {
            const onClick = vi.fn();
            await show(() => {
                dismiss = toastService.showPersistentToast(
                    'A new version is ready.',
                    {label: 'Update now', busyLabel: 'Updating…', onClick},
                    {title: 'Update available'},
                );
            });

            await act(async () => {
                fireEvent.click(await screen.findByRole('button', {name: 'Update now'}));
            });

            expect(onClick).toHaveBeenCalledTimes(1);
            expect(await screen.findByText('Updating…')).toBeInTheDocument();
            expect(screen.queryByRole('button', {name: 'Update now'})).not.toBeInTheDocument();
            // Still closable, in case the work behind the action never finishes.
            expect(screen.getByRole('button', {name: /close/i})).toBeInTheDocument();
        });
    });

    describe('toast dismissal', () => {
        it('closes the toast when the close button is clicked', async () => {
            await show(() => toastService.showSuccessToast('Success message'));
            expect(await screen.findByText('Success message')).toBeInTheDocument();

            await act(async () => {
                fireEvent.click(screen.getByRole('button', {name: /close/i}));
            });

            await waitFor(() => {
                expect(screen.queryByText('Success message')).not.toBeInTheDocument();
            });
        });
    });

    describe('showLoadingToast', () => {
        it('shows a sticky loading toast that morphs into a closable success toast', async () => {
            let handle!: ReturnType<typeof toastService.showLoadingToast>;
            await show(() => {
                handle = toastService.showLoadingToast('Sending…');
            });

            expect(await screen.findByText('Sending…')).toBeInTheDocument();
            // No close button while loading — the user shouldn't be able to
            // dismiss feedback for an in-flight operation.
            expect(screen.queryByRole('button', {name: /close/i})).not.toBeInTheDocument();

            await act(async () => {
                handle.update('All done', 'success');
            });

            expect(await screen.findByText('All done')).toBeInTheDocument();
            expect(screen.queryByText('Sending…')).not.toBeInTheDocument();
            // ...and the close button comes back once the work has resolved.
            expect(screen.getByRole('button', {name: /close/i})).toBeInTheDocument();
        });

        it('morphs into an error toast', async () => {
            let handle!: ReturnType<typeof toastService.showLoadingToast>;
            await show(() => {
                handle = toastService.showLoadingToast('Sending…');
            });

            await act(async () => {
                handle.update('Boom', 'error');
            });

            expect(await screen.findByText('Boom')).toBeInTheDocument();
        });

        it('dismiss() removes the loading toast without showing a result', async () => {
            let handle!: ReturnType<typeof toastService.showLoadingToast>;
            await show(() => {
                handle = toastService.showLoadingToast('Sending…');
            });

            expect(await screen.findByText('Sending…')).toBeInTheDocument();

            await act(async () => {
                handle.dismiss();
            });

            await waitFor(() => {
                expect(screen.queryByText('Sending…')).not.toBeInTheDocument();
            });
        });
    });

    describe('console logging', () => {
        // Toasts are transient, so the console is the only trail of what was shown.
        it('logs each toast type at the matching console level', async () => {
            const logSpy = vi.spyOn(console, 'log').mockImplementation(() => {});
            const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
            const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});

            await show(() => toastService.showSuccessToast('Test success'));
            expect(logSpy).toHaveBeenCalledWith('[Toast SUCCESS]', 'Test success');

            await show(() => toastService.showWarningToast('Test warning'));
            expect(warnSpy).toHaveBeenCalledWith('[Toast WARNING]', 'Test warning');

            await show(() => toastService.showErrorToast('Test error'));
            expect(errorSpy).toHaveBeenCalledWith('[Toast ERROR]', 'Test error');

            await show(() => toastService.showInfoToast('Test info'));
            expect(logSpy).toHaveBeenCalledWith('[Toast INFO]', 'Test info');

            logSpy.mockRestore();
            warnSpy.mockRestore();
            errorSpy.mockRestore();
        });

        it('routes showToast to the right console level for each type', async () => {
            const logSpy = vi.spyOn(console, 'log').mockImplementation(() => {});
            const warnSpy = vi.spyOn(console, 'warn').mockImplementation(() => {});
            const errorSpy = vi.spyOn(console, 'error').mockImplementation(() => {});

            await show(() => toastService.showToast('Success', 'success'));
            expect(logSpy).toHaveBeenCalledWith('[Toast SUCCESS]', 'Success');

            await show(() => toastService.showToast('Warning', 'warning'));
            expect(warnSpy).toHaveBeenCalledWith('[Toast WARNING]', 'Warning');

            await show(() => toastService.showToast('Error', 'error'));
            expect(errorSpy).toHaveBeenCalledWith('[Toast ERROR]', 'Error');

            await show(() => toastService.showToast('Info', 'info'));
            expect(logSpy).toHaveBeenCalledWith('[Toast INFO]', 'Info');

            logSpy.mockRestore();
            warnSpy.mockRestore();
            errorSpy.mockRestore();
        });
    });
});

describe('toast theme', () => {
    afterEach(async () => {
        localStorage.removeItem(APPEARANCE_STORAGE_KEY);
        await act(async () => {
            window.dispatchEvent(new Event('dd-appearance-change'));
            notifications.clean();
        });
    });

    it('follows the tenant colours rather than the fixed default theme', async () => {
        const primary = '#b4005a';
        localStorage.setItem(APPEARANCE_STORAGE_KEY, JSON.stringify({user: null, tenant: {primary}}));
        await act(async () => {
            window.dispatchEvent(new Event('dd-appearance-change'));
        });

        await show(() => toastService.showInfoToast('Branded'));

        expect(await screen.findByText('Branded')).toBeInTheDocument();
        const brandShade = createDfrntTheme({primary, highContrast: false}).colors?.brand?.[6];
        expect(brandShade).toBeDefined();
        expect(brandShade).not.toBe(dfrntTheme.colors?.brand?.[6]);
        const styles = [...document.querySelectorAll('style')].map(el => el.textContent ?? '').join('');
        expect(styles.toLowerCase()).toContain(brandShade!.toLowerCase());
    });
});
