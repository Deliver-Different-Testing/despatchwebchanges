/**
 * React Toast Service
 *
 * A fully independent toast notification service built on Mantine notifications.
 * It is standalone by design: the first call lazily mounts a single
 * `<Notifications/>` inside its own React root and its own `MantineProvider`, so
 * it can be called from anywhere — including islands that are still MUI and have
 * no Mantine provider of their own.
 *
 * The public type surface lives in `./toastTypes` and is re-exported here, so the
 * ~64 type-only consumers keep importing from this module.
 */

import React, {useMemo} from 'react';
import {createRoot} from 'react-dom/client';
import {Button, Group, MantineProvider, Stack, Text} from '@mantine/core';
import {Notifications, notifications} from '@mantine/notifications';
import {createDfrntTheme, dfrntCssVariablesResolver} from '../theme/dfrntMantineTheme';
import {toThemeAppearance} from '../theme/appearance';
import {useAppearance} from '../hooks/useAppearance';
import {ColorModeProvider, useColorMode} from '../hooks/useColorMode';
import type {PersistentToastOptions, ToastAction, ToastHandle, ToastService, ToastType} from './toastTypes';

export type {PersistentToastOptions, ShowToastFn, ToastAction, ToastHandle, ToastService, ToastType} from './toastTypes';

/** Own root, so it reads the colour mode and appearance itself rather than inheriting an island's. */
const ToastHost: React.FC = () => {
    const {mode} = useColorMode();
    const {resolved, systemPrefersMoreContrast} = useAppearance();
    const theme = useMemo(
        () => createDfrntTheme(toThemeAppearance(resolved, systemPrefersMoreContrast)),
        [resolved, systemPrefersMoreContrast],
    );
    return (
        <MantineProvider
            theme={theme}
            cssVariablesResolver={dfrntCssVariablesResolver}
            forceColorScheme={mode}
        >
            <Notifications position="top-right" zIndex={TOAST_Z_INDEX}/>
        </MantineProvider>
    );
};

/** Maps a toast type onto its Mantine theme colour (the DFRNT semantic ramp). */
export function toastColor(type: ToastType): string {
    switch (type) {
        case 'success': return 'green';
        case 'warning': return 'orange';
        case 'error': return 'red';
        case 'info':
        default: return 'brand';
    }
}

const AUTO_CLOSE_MS = 5000;
const NOTIFICATIONS_ROOT_ID = 'mantine-notifications-root';

/**
 * Toasts sit above everything, including MUI dialogs (1300), Bootstrap modals
 * (1050) and HERE map bubbles (~1001). Mantine's default overlay z-index of 400
 * would put them behind all three, and "save from a dialog → toast" is the
 * commonest path in the app.
 */
const TOAST_Z_INDEX = 9999;

/** Mantine's notification close button ships unlabelled, so name it for screen readers. */
const CLOSE_BUTTON_PROPS = {'aria-label': 'Close notification'};

class ToastServiceImpl implements ToastService {
    private mounted = false;
    private idCounter = 0;

    private ensureMounted(): void {
        if (this.mounted || typeof document === 'undefined') return;
        const el = document.createElement('div');
        el.id = NOTIFICATIONS_ROOT_ID;
        document.body.appendChild(el);
        createRoot(el).render(
            <ColorModeProvider><ToastHost/></ColorModeProvider>,
        );
        this.mounted = true;
    }

    /** Toasts are transient, so the console is the only trail of what was shown. */
    private logToConsole(type: ToastType | 'loading', message: string): void {
        const prefix = `[Toast ${type.toUpperCase()}]`;
        switch (type) {
            case 'error':
                console.error(prefix, message);
                break;
            case 'warning':
                console.warn(prefix, message);
                break;
            default:
                console.log(prefix, message);
        }
    }

    /** Wraps the message with an inline action button when one is supplied. */
    private renderMessage(id: string, message: string, action?: ToastAction): React.ReactNode {
        if (!action) return message;
        return (
            <Group component="span" display="inline-flex" gap="xs" wrap="nowrap">
                {message}
                <Button size="compact-xs" variant="light" onClick={() => this.runAction(id, action)}>
                    {action.label}
                </Button>
            </Group>
        );
    }

    private runAction(id: string, action: ToastAction): void {
        action.onClick();
        if (!action.busyLabel) {
            notifications.hide(id);
            return;
        }
        notifications.update({
            id,
            message: action.busyLabel,
            loading: true,
            autoClose: false,
        });
    }

    showToast(message: string, type: ToastType, action?: ToastAction): void {
        this.ensureMounted();
        const id = `toast-${++this.idCounter}`;
        notifications.show({
            id,
            message: this.renderMessage(id, message, action),
            color: toastColor(type),
            autoClose: action?.persistent ? false : AUTO_CLOSE_MS,
            ...(action?.persistent ? {role: 'status', 'aria-live': 'polite'} : {}),
            closeButtonProps: CLOSE_BUTTON_PROPS,
        });
        this.logToConsole(type, message);
    }

    showSuccessToast(message: string, action?: ToastAction): void {
        this.showToast(message, 'success', action);
    }

    showWarningToast(message: string, action?: ToastAction): void {
        this.showToast(message, 'warning', action);
    }

    showErrorToast(message: string, action?: ToastAction): void {
        this.showToast(message, 'error', action);
    }

    showInfoToast(message: string, action?: ToastAction): void {
        this.showToast(message, 'info', action);
    }

    /** Stays until its action is used or the returned function is called. */
    showPersistentToast(message: string, action: ToastAction, options: PersistentToastOptions = {}): () => void {
        this.ensureMounted();
        const id = `toast-${++this.idCounter}`;
        notifications.show({
            id,
            title: options.title,
            icon: options.icon,
            // The action is the point of a persistent toast, so it gets its own row and full emphasis.
            message: (
                <Stack component="span" gap="sm" align="flex-start">
                    <Text component="span" size="sm">{message}</Text>
                    <Button size="xs" onClick={() => this.runAction(id, action)}>
                        {action.label}
                    </Button>
                </Stack>
            ),
            color: toastColor('info'),
            autoClose: false,
            closeButtonProps: CLOSE_BUTTON_PROPS,
        });
        this.logToConsole('info', message);
        return () => notifications.hide(id);
    }

    showLoadingToast(message: string): ToastHandle {
        this.ensureMounted();
        const id = `toast-${++this.idCounter}`;
        notifications.show({
            id,
            message,
            loading: true,
            autoClose: false,
        });
        this.logToConsole('loading', message);
        return {
            update: (nextMessage, nextType, action) => {
                notifications.update({
                    id,
                    message: this.renderMessage(id, nextMessage, action),
                    color: toastColor(nextType),
                    loading: false,
                    autoClose: AUTO_CLOSE_MS,
                    // `update` merges, so the close button suppressed for the
                    // loading state has to be turned back on explicitly.
                    withCloseButton: true,
                    closeButtonProps: CLOSE_BUTTON_PROPS,
                });
                this.logToConsole(nextType, nextMessage);
            },
            dismiss: () => notifications.hide(id),
        };
    }
}

export const toastService = new ToastServiceImpl();

export default toastService;
