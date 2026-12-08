/**
 * Shared primitives for the DFRNT (Mantine) dialog design language.
 *
 * The Mantine replacement for `dialogs/shared`. New/migrated dialogs compose
 * <DialogShell> + <DialogHeader> + <DialogFooter>; the MUI `shared/` exports
 * are retired once every dialog has moved over.
 */
export {DialogShell, dialogSize} from './DialogShell';
export {DialogHeader} from './DialogHeader';
export {DialogFooter} from './DialogFooter';
export {
    headerColors,
    headerAccents,
    headerSurfaceAccent,
    headerChromeStyle,
    headerChipProps,
    headerOnColor,
    headerAccentColor,
    headerOverlayColor,
    sectionPaperProps,
    sectionLabelProps,
    dialogContentBg,
    dialogFooterBorder,
    dialogHeaderBorder,
    dialogShellStyles,
    dialogStickyChromeStyle,
} from './styles';
export type {HeaderVariant} from './styles';
export {ReasonField, isReasonValid, REASON_MIN_LENGTH, REASON_MAX_LENGTH, REASON_TOO_SHORT_MESSAGE} from './ReasonField';
export type {ReasonFieldProps} from './ReasonField';
export {PriceDelta} from './PriceDelta';
export type {PriceDeltaProps} from './PriceDelta';
export {SummaryCard} from './SummaryCard';
export type {SummaryCardProps} from './SummaryCard';
export {PricingSummaryCards, getMarginColor} from './PricingSummaryCards';
export type {PricingSummaryCardsProps, PricingTotals} from './PricingSummaryCards';
export {AgentEmailFields} from './AgentEmailFields';
export type {AgentEmailState} from './AgentEmailFields';
export type {DialogFooterProps} from "./DialogFooterProps";
export type {DialogShellProps} from "./DialogShellProps";
export type {DialogHeaderProps} from "./DialogHeaderProps";
export {ValueChip} from './ValueChip';
export type {ValueChipProps} from './ValueChip';
