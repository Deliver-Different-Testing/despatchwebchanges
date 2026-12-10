import {useState, useCallback, useRef} from 'react';
import type {IJob} from '../JobDetails.types';
import {podMediaJobId} from '../JobDetails.types';
import {loadDialog} from '../../../dialogs/dialogRegistry';
import {getPodReportUrl, getPodSpreadsheetUrl, getOverlayDocumentUrl, getJobOverlayDocuments} from '../../../../api/jobDetailApi';
import type {OverlayDocument} from '../../../../api/jobDetailApi';
import type {RefObject} from 'react';
import type {UseJobActionsOptions} from './useJobActions.types';

interface UsePodActionsParams {
    jobRef: RefObject<IJob | undefined>;
    showToast: UseJobActionsOptions['showToast'];
}

export function usePodActions({jobRef, showToast}: UsePodActionsParams) {
    // ── POD Handlers ───────────────────────────────────────────────
    const handlePodUpload = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        void loadDialog('JobFileUpload').then(d => d.open(podMediaJobId(j), 'POD', j.completedTime));
    }, [jobRef]);

    const handlePodReport = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getPodReportUrl(podMediaJobId(j)), '_blank');
    }, [jobRef]);

    const handlePodSpreadsheet = useCallback(() => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getPodSpreadsheetUrl(podMediaJobId(j)), '_blank');
    }, [jobRef]);

    // Extra overlay documents (invoices, manifests, etc.) offered in the export menu. Fetched lazily the
    // first time the menu opens for a job — avoids an HTTP call on every job-detail open.
    const [overlayDocuments, setOverlayDocuments] = useState<OverlayDocument[]>([]);

    const [overlayDocumentsLoading, setOverlayDocumentsLoading] = useState(false);

    const overlayFetchedForJob = useRef<number | null>(null);

    const fetchOverlayDocuments = useCallback(async () => {
        const j = jobRef.current;
        if (!j || overlayFetchedForJob.current === j.id) return;
        overlayFetchedForJob.current = j.id;
        setOverlayDocumentsLoading(true);
        try {
            setOverlayDocuments(await getJobOverlayDocuments(podMediaJobId(j)));
        } catch {
            setOverlayDocuments([]);
        } finally {
            setOverlayDocumentsLoading(false);
        }
    }, [jobRef]);

    const handleDownloadOverlay = useCallback((documentType: string) => {
        const j = jobRef.current;
        if (!j) return;
        window.open(getOverlayDocumentUrl(podMediaJobId(j), documentType), '_blank');
    }, [jobRef]);

    const handleSendPodEmail = useCallback(async () => {
        const j = jobRef.current;
        if (!j) return;
        const result = await (await loadDialog('SendPod')).open({
            jobId: podMediaJobId(j),
            jobNo: j.jobNo,
            clientName: j.clientName,
            driverName: j.courierData?.courierName || '',
            deliveryAddress: j.deliveryAddress?.fullAddress || '',
            deliveryDateTime: j._completedTimeLongStr || '',
            bookingContactEmail: j.bookingContactEmail || undefined,
            trackingEmail: j.trackingEmail || undefined,
        });
        if (result) {
            showToast('POD report queued for sending', 'success');
        }
    }, [showToast, jobRef]);

    return {
        handlePodUpload,
        handlePodReport,
        handlePodSpreadsheet,
        overlayDocuments,
        overlayDocumentsLoading,
        fetchOverlayDocuments,
        handleDownloadOverlay,
        handleSendPodEmail,
    };
}
