/**
 * Global Settings page, reached from the sidebar.
 *
 * Account-wide preferences that used to be scattered across each dashboard's
 * gear-icon dialog live here instead — starting with Auto-mate, the AI
 * job-briefing feature. The Auto-mate toggles apply immediately. The address
 * format section below is the exception: it edits a draft and only persists
 * on "Save", so leaving with unsaved changes is guarded (see
 * `unsavedChangesGuard.ts`) both for in-app navigation and tab close/refresh.
 */

import React, {useCallback, useEffect, useRef, useState} from 'react';
import {Badge, Box, Button, Group, Stack, Text, Title, Tooltip} from '@mantine/core';
import styles from './SettingsPage.module.css';
import {ArrowLeftRight, EyeOff, Flag, MapPin, Palette, RotateCcw, Save, SwatchBook, TriangleAlert} from 'lucide-react';
import {SectionHeading, SettingRadioGroup, SettingRow} from '../../components/common/settings-controls/SettingsControls';
import {AutoMateLogo} from '../../components/common/auto-mate-logo/AutoMateLogo';
import {Icon} from '../../components/common/icon/Icon';
import {ActionButton, ACTION_BUTTON_GLYPH_SIZE} from '../../components/common/action-button';
import {useColorMode, type ColorModePreference} from '../../hooks/useColorMode';
import {aiAccentColor} from '../../theme/designTokens';
import {
    isAiEnabled,
    isAiAutoOpenEnabled,
    isAiChatEnabled,
    setAiChatEnabled,
    setAiEnabled,
    setAiAutoOpenEnabled,
    loadAutoMateFromServer,
} from '../../utils/aiSettings';
import {
    isPanelHideButtonEnabled,
    setPanelHideButtonEnabled,
    loadPanelHideButtonSettingFromServer,
} from '../../utils/panelHideButtonSettings';
import {
    isJobChainPictureEnabled,
    setJobChainPictureEnabled,
    loadJobChainPictureSettingFromServer,
} from '../../utils/jobChainPictureSettings';
import {AddressFormatEditor} from './AddressFormatEditor';
import {AppearanceSettingsSection} from './AppearanceSettingsSection';
import {parseAddressFormatJson, serializeAddressFormatJson} from '../../components/job-list/jobAddressFormat';
import type {AddressFormatSides, AddressLineFormat} from '../../types/address';
import {StaffPreferenceKey} from '../../types/enums/staff-preference-key.enum';
import {deletePreference, getPreference, savePreference} from '../../api/preferencesApi';
import {getTenantAddressFormatDefault} from '../../api/tenantSettingsApi';
import {DialogShell, dialogSize, DialogHeader, DialogFooter} from '../../components/dialogs/shared/mantine';
import {toastService} from '../../services/toastService';
import {registerUnsavedChangesGuard, type LeaveDecision} from '../../routes/unsavedChangesGuard';
import {getSession} from '../../api/session';
import {useCourierFlagLastDelivery} from '../../hooks/useCourierFlagLastDelivery';
import {useNavStyle} from '../../hooks/useNavStyle';
import {NAV_STYLE_CHOICES, type NavStyleChoice} from '../../services/navStylePreference';
import {lastDeliveryChoiceOptions, type LastDeliveryChoice} from '../../services/courierFlagLastDeliveryPreference';

const EMPTY_FORMAT: AddressLineFormat = {line1: [], line2: []};

const APPEARANCE_OPTIONS: {value: ColorModePreference; label: string}[] = [
    {value: 'system', label: 'Match device'},
    {value: 'light', label: 'Light'},
    {value: 'dark', label: 'Dark'},
];

export const SettingsPage: React.FC = () => {
    const {preference: colorPreference, setPreference: setColorPreference} = useColorMode();
    const [aiEnabled, setAiEnabledState] = useState<boolean>(isAiEnabled);
    const isUsCustomer = getSession().isUsCustomer ?? false;
    const courierFlag = useCourierFlagLastDelivery(isUsCustomer);
    const navStyle = useNavStyle();
    const [aiAutoOpen, setAiAutoOpenState] = useState<boolean>(isAiAutoOpenEnabled);
    const [aiChat, setAiChatState] = useState<boolean>(isAiChatEnabled);
    const [hideButtonEnabled, setHideButtonEnabledState] = useState<boolean>(isPanelHideButtonEnabled);
    const [chainPictureEnabled, setChainPictureEnabledState] = useState<boolean>(isJobChainPictureEnabled);

    // Address format: draft state the user edits freely, and the last-saved
    // baseline it's compared against for the Save button / leave guard. Each
    // side (pickup/delivery) is independent; "Reset to default" is the one
    // exception that still applies immediately to both, since it means "stop
    // overriding, follow the tenant default from now on" rather than "stage
    // an edit".
    const [pickupSaved, setPickupSaved] = useState<AddressLineFormat>(EMPTY_FORMAT);
    const [deliverySaved, setDeliverySaved] = useState<AddressLineFormat>(EMPTY_FORMAT);
    const [pickupDraft, setPickupDraft] = useState<AddressLineFormat>(EMPTY_FORMAT);
    const [deliveryDraft, setDeliveryDraft] = useState<AddressLineFormat>(EMPTY_FORMAT);
    const [hasAddressOverride, setHasAddressOverride] = useState(false);
    const [addressLoadError, setAddressLoadError] = useState(false);
    // Remembered so Save can tell "still following the tenant default" apart
    // from "coincidentally identical to it right now" — only a side that
    // actually differs from this gets persisted as an explicit override.
    const [tenantDefaults, setTenantDefaults] = useState<AddressFormatSides>({pickup: null, delivery: null});
    const [leaveResolver, setLeaveResolver] = useState<((decision: LeaveDecision) => void) | null>(null);

    const isDirty = JSON.stringify({pickup: pickupDraft, delivery: deliveryDraft})
        !== JSON.stringify({pickup: pickupSaved, delivery: deliverySaved});

    useEffect(() => {
        let cancelled = false;
        (async () => {
            const [userResult, tenantResult] = await Promise.allSettled([
                getPreference(StaffPreferenceKey.DispatchAddressFormat),
                getTenantAddressFormatDefault(),
            ]);

            if (userResult.status === 'rejected') {
                console.error('Failed to load address format preference:', userResult.reason);
            }
            if (tenantResult.status === 'rejected') {
                console.error('Failed to load tenant address format default:', tenantResult.reason);
            }

            const userSides = userResult.status === 'fulfilled'
                ? parseAddressFormatJson(userResult.value) : {pickup: null, delivery: null};
            const tenantSides = tenantResult.status === 'fulfilled'
                ? parseAddressFormatJson(tenantResult.value) : {pickup: null, delivery: null};

            const pickup = userSides.pickup ?? tenantSides.pickup ?? EMPTY_FORMAT;
            const delivery = userSides.delivery ?? tenantSides.delivery ?? EMPTY_FORMAT;

            if (!cancelled) {
                setPickupSaved(pickup);
                setPickupDraft(pickup);
                setDeliverySaved(delivery);
                setDeliveryDraft(delivery);
                setHasAddressOverride(!!(userSides.pickup || userSides.delivery));
                setAddressLoadError(tenantResult.status === 'rejected');
                if (tenantResult.status === 'fulfilled') setTenantDefaults(tenantSides);
            }
        })();
        return () => {
            cancelled = true;
        };
    }, []);

    // localStorage is a synchronous read-through cache of the server value, so
    // the toggles paint instantly from whatever this browser last saw, then
    // reconcile once the server round-trip resolves (same pattern as dispatch
    // layout sync) — this is what carries a setting to another device.
    useEffect(() => {
        void loadAutoMateFromServer().then(() => {
            setAiEnabledState(isAiEnabled());
            setAiAutoOpenState(isAiAutoOpenEnabled());
            setAiChatState(isAiChatEnabled());
        });
    }, []);

    useEffect(() => {
        void loadPanelHideButtonSettingFromServer().then(() => {
            setHideButtonEnabledState(isPanelHideButtonEnabled());
        });
    }, []);

    useEffect(() => {
        void loadJobChainPictureSettingFromServer().then(
            () => setChainPictureEnabledState(isJobChainPictureEnabled()),
            () => undefined,
        );
    }, []);

    const toggleChainPicture = () => {
        const next = !chainPictureEnabled;
        setChainPictureEnabledState(next);
        setJobChainPictureEnabled(next);
    };

    const toggleAiEnabled = () => {
        const next = !aiEnabled;
        setAiEnabledState(next);
        setAiEnabled(next);
    };

    const toggleAiAutoOpen = () => {
        const next = !aiAutoOpen;
        setAiAutoOpenState(next);
        setAiAutoOpenEnabled(next);
    };

    const toggleAiChat = () => {
        const next = !aiChat;
        setAiChatState(next);
        setAiChatEnabled(next);
    };

    const toggleHideButtonEnabled = () => {
        const next = !hideButtonEnabled;
        setHideButtonEnabledState(next);
        setPanelHideButtonEnabled(next);
    };

    const saveAddressFormat = useCallback(async (pickup: AddressLineFormat, delivery: AddressLineFormat) => {
        // A side that still matches the tenant default is saved as `null`
        // (no override) rather than a snapshot, so it keeps following the
        // tenant default if that default changes later.
        const toPersist = (draft: AddressLineFormat, tenantDefault: AddressLineFormat | null) =>
            JSON.stringify(draft) === JSON.stringify(tenantDefault ?? EMPTY_FORMAT) ? null : draft;

        const pickupToPersist = toPersist(pickup, tenantDefaults.pickup);
        const deliveryToPersist = toPersist(delivery, tenantDefaults.delivery);

        if (pickupToPersist === null && deliveryToPersist === null) {
            await deletePreference(StaffPreferenceKey.DispatchAddressFormat);
        } else {
            await savePreference(
                StaffPreferenceKey.DispatchAddressFormat,
                serializeAddressFormatJson({pickup: pickupToPersist, delivery: deliveryToPersist}),
            );
        }
        setPickupSaved(pickup);
        setDeliverySaved(delivery);
        setHasAddressOverride(pickupToPersist !== null || deliveryToPersist !== null);
    }, [tenantDefaults]);

    const handleSaveClick = () => {
        void saveAddressFormat(pickupDraft, deliveryDraft)
            .then(() => toastService.showSuccessToast('Address format saved'))
            .catch((error) => {
                console.error('Failed to save address format preference:', error);
                toastService.showErrorToast("Couldn't save address format. Check your connection and try again.");
            });
    };

    const handleResetAddressFormat = () => {
        void deletePreference(StaffPreferenceKey.DispatchAddressFormat)
            .then(
                () => applyTenantAddressFormat(),
                (error) => {
                    console.error('Failed to reset address format preference:', error);
                    toastService.showErrorToast("Couldn't reset address format. Check your connection and try again.");
                },
            );
    };

    const showTenantSides = (tenantSides: AddressFormatSides) => {
        const pickup = tenantSides.pickup ?? EMPTY_FORMAT;
        const delivery = tenantSides.delivery ?? EMPTY_FORMAT;
        setPickupSaved(pickup);
        setPickupDraft(pickup);
        setDeliverySaved(delivery);
        setDeliveryDraft(delivery);
    };

    const applyTenantAddressFormat = () => {
        setHasAddressOverride(false);
        void getTenantAddressFormatDefault()
            .then((tenantJson) => {
                const tenantSides = parseAddressFormatJson(tenantJson);
                showTenantSides(tenantSides);
                setTenantDefaults(tenantSides);
            })
            .catch((error) => {
                console.error('Failed to load tenant address format default:', error);
                // The override is already gone server-side, so the user's old format must not stay
                // on screen as if saved: fall back to the default loaded on mount.
                if (tenantDefaults.pickup || tenantDefaults.delivery) {
                    showTenantSides(tenantDefaults);
                } else {
                    toastService.showErrorToast("Address format reset, but the default couldn't load. Reload the page to see it.");
                }
            });
    };

    // Refs so the guard (registered once) and the beforeunload listener always
    // see the latest draft/saved values without re-registering on every edit.
    const draftRef = useRef({pickup: pickupDraft, delivery: deliveryDraft});
    draftRef.current = {pickup: pickupDraft, delivery: deliveryDraft};
    const savedRef = useRef({pickup: pickupSaved, delivery: deliverySaved});
    savedRef.current = {pickup: pickupSaved, delivery: deliverySaved};

    useEffect(() => {
        return registerUnsavedChangesGuard({
            isDirty: () => JSON.stringify(draftRef.current) !== JSON.stringify(savedRef.current),
            promptToLeave: () => new Promise<LeaveDecision>((resolve) => setLeaveResolver(() => resolve)),
            save: () => saveAddressFormat(draftRef.current.pickup, draftRef.current.delivery).catch((error) => {
                toastService.showErrorToast("Couldn't save address format, so you're still on this page. Try again.");
                throw error;
            }),
        });
    }, [saveAddressFormat]);

    useEffect(() => {
        const handler = (event: BeforeUnloadEvent) => {
            if (JSON.stringify(draftRef.current) === JSON.stringify(savedRef.current)) return;
            event.preventDefault();
            event.returnValue = '';
        };
        window.addEventListener('beforeunload', handler);
        return () => window.removeEventListener('beforeunload', handler);
    }, []);

    const resolveLeavePrompt = (decision: LeaveDecision) => {
        leaveResolver?.(decision);
        setLeaveResolver(null);
    };

    return (
        <Box className={styles.page}>
            <Title order={3} fw={600} mb={4}>Settings</Title>
            <Text fz="sm" c="dimmed" mb={24}>These settings apply to your account only.</Text>

            <div className={styles.columns}>
                <div className={styles.preferences}>
                    <Box>
                        <SectionHeading
                            icon={<AutoMateLogo size={28}/>}
                            title="Auto-mate"
                            accent={aiAccentColor}
                        />

                        <Stack gap={16}>
                            <SettingRow
                                title="Show Auto-mate briefings"
                                badge={
                                    <Badge
                                        size="xs"
                                        c="white"
                                        style={{'--badge-bg': aiAccentColor} as React.CSSProperties}
                                    >
                                        BETA
                                    </Badge>
                                }
                                description="Adds a short AI briefing to job details, the task dashboard, operations and
                                    driver compliance pages: what's happening, what needs attention, and key facts."
                                accent={aiAccentColor}
                                checked={aiEnabled}
                                onToggle={toggleAiEnabled}
                            />

                            {/* Only meaningful while briefings are on, so the row is
                                disabled and dimmed when they are off. */}
                            <SettingRow
                                title="Expand briefings automatically"
                                description={`Show briefings expanded instead of waiting for a click.${aiEnabled ? '' : ' Turn on briefings first.'}`}
                                accent={aiAccentColor}
                                checked={aiAutoOpen}
                                disabled={!aiEnabled}
                                onToggle={toggleAiAutoOpen}
                            />

                            <SettingRow
                                title="Auto-mate chat assistant"
                                description="Adds a chat window to every page where you can ask Auto-mate how to do things
                                    in Despatch, with answers drawn from the help articles."
                                accent={aiAccentColor}
                                checked={aiChat}
                                onToggle={toggleAiChat}
                            />
                        </Stack>
                    </Box>

                    <Box>
                        <SectionHeading
                            icon={<Icon lucide={Palette} size={20}/>}
                            title="Appearance"
                        />

                        <SettingRadioGroup
                            title="Theme"
                            description="Choose Light or Dark, or Match device."
                            value={colorPreference}
                            options={APPEARANCE_OPTIONS}
                            onChange={setColorPreference}
                        />

                        <Box mt={16}>
                            <SettingRadioGroup<NavStyleChoice>
                                title="Navigation style"
                                description="Choose the classic top bar with a menu drawer, or the DFRNT sidebar.
                                    Your admin sets the company default."
                                value={navStyle.userOverride ?? 'default'}
                                options={NAV_STYLE_CHOICES}
                                onChange={(choice) => void navStyle.saveOverride(choice === 'default' ? null : choice)}
                            />
                        </Box>

                    </Box>

                    <Box>
                        <SectionHeading
                            icon={<Icon lucide={EyeOff} size={20}/>}
                            title="Dashboard"
                        />

                        <SettingRow
                            title="Show hide button on each panel"
                            description="Adds a hide icon to each panel header on custom Dispatch and Job search
                                layouts. You can still use the Show/Hide Panels dialog."
                            checked={hideButtonEnabled}
                            onToggle={toggleHideButtonEnabled}
                        />

                        <SettingRow
                            title="Show job chain picture"
                            description="Shows a line of icons above the job tabs, one per job in a multi-leg
                                shipment. Click an icon to open that job."
                            checked={chainPictureEnabled}
                            onToggle={toggleChainPicture}
                        />
                    </Box>

                    <Box>
                        <SectionHeading
                            icon={<Icon lucide={Flag} size={20}/>}
                            title="Driver flags"
                        />

                        <SettingRadioGroup<LastDeliveryChoice>
                            title="Last delivery"
                            description="Choose what driver flags on the Dispatch and Courier maps show about each
                                driver's last delivery. Your admin sets the company default."
                            value={courierFlag.userOverride ?? 'default'}
                            options={lastDeliveryChoiceOptions(isUsCustomer, courierFlag.tenantDefault)}
                            onChange={(choice) => void courierFlag.saveOverride(choice === 'default' ? null : choice)}
                        />
                    </Box>
                </div>

                <div className={styles.secondColumn}>
                    <Box className={styles.addressFormat}>
                        <SectionHeading
                            icon={<Icon lucide={MapPin} size={20}/>}
                            title="Address format"
                        />

                        <Text fz="sm" c="dimmed" mb={12}>
                            Choose which fields appear in pickup and delivery addresses, and which line each
                            sits on. Your admin sets the default. Changes aren&apos;t applied until you save.
                        </Text>

                        {addressLoadError && (
                            <Text fz="sm" c="orange" mb={12}>
                                Couldn&apos;t load your organisation&apos;s default format. Showing your saved
                                format instead. Refresh to try again.
                            </Text>
                        )}

                        <div className={styles.editors}>
                            <Stack gap={8}>
                                <Group justify="space-between">
                                    <Text fz="sm" fw={600}>Pickup</Text>
                                    <ActionButton
                                        size="compact"
                                        leftSection={<Icon lucide={ArrowLeftRight} size={ACTION_BUTTON_GLYPH_SIZE}/>}
                                        onClick={() => setDeliveryDraft(pickupDraft)}
                                    >
                                        Copy to delivery
                                    </ActionButton>
                                </Group>
                                <AddressFormatEditor value={pickupDraft} onChange={setPickupDraft}/>
                            </Stack>

                            <Stack gap={8}>
                                <Group justify="space-between">
                                    <Text fz="sm" fw={600}>Delivery</Text>
                                    <ActionButton
                                        size="compact"
                                        leftSection={<Icon lucide={ArrowLeftRight} size={ACTION_BUTTON_GLYPH_SIZE}/>}
                                        onClick={() => setPickupDraft(deliveryDraft)}
                                    >
                                        Copy to pickup
                                    </ActionButton>
                                </Group>
                                <AddressFormatEditor value={deliveryDraft} onChange={setDeliveryDraft}/>
                            </Stack>
                        </div>

                        <Group justify="space-between" mt={16}>
                            <Tooltip label="Already using the default" disabled={hasAddressOverride}>
                                <span>
                                    <ActionButton
                                        leftSection={<Icon lucide={RotateCcw} size={ACTION_BUTTON_GLYPH_SIZE}/>}
                                        onClick={handleResetAddressFormat}
                                        disabled={!hasAddressOverride}
                                    >
                                        Reset to default
                                    </ActionButton>
                                </span>
                            </Tooltip>
                            <ActionButton
                                leftSection={<Icon lucide={Save} size={ACTION_BUTTON_GLYPH_SIZE}/>}
                                onClick={handleSaveClick}
                                disabled={!isDirty}
                            >
                                Save changes
                            </ActionButton>
                        </Group>
                    </Box>

                    <Box>
                        <SectionHeading
                            icon={<Icon lucide={SwatchBook} size={20}/>}
                            title="Colours and contrast"
                        />
                        <Text fz="sm" c="dimmed" mb={16}>
                            Choose your own colours and contrast for Despatch. Anything you leave empty uses
                            your company’s branding.
                        </Text>
                        <AppearanceSettingsSection/>
                    </Box>
                </div>
            </div>

            <DialogShell
                opened={leaveResolver !== null}
                onClose={() => resolveLeavePrompt('stay')}
                size={dialogSize.sm}
                label="Unsaved address format changes"
            >
                <DialogHeader
                    variant="warning"
                    icon={<Icon lucide={TriangleAlert}/>}
                    title="Unsaved changes"
                    onClose={() => resolveLeavePrompt('stay')}
                />
                <Box p={24}>
                    <Text>Leaving now will discard your address format edits.</Text>
                </Box>
                <DialogFooter
                    onCancel={() => resolveLeavePrompt('stay')}
                    cancelLabel="Stay on page"
                    onConfirm={() => resolveLeavePrompt('save-and-leave')}
                    confirmLabel="Save and leave"
                    secondaryAction={
                        <Button variant="subtle" color="red" onClick={() => resolveLeavePrompt('discard')}>
                            Leave without saving
                        </Button>
                    }
                />
            </DialogShell>
        </Box>
    );
};

export default SettingsPage;
