import React from 'react';
import {RequestAgentQuotesDialog, type RequestAgentQuotesDialogProps} from './RequestAgentQuotesDialog';
import {ReactQueryProvider} from '../../../api';
import {islandTree} from '../../../theme/DfrntMantineProvider';
import {createDialogHost} from '../../../utils/reactDialogHost';
import type {ToastService} from '../../../services/toastTypes';

export type OpenRequestAgentQuotesDialogOptions = Omit<RequestAgentQuotesDialogProps, 'open' | 'onClose' | 'showToast'>;

const host = createDialogHost<OpenRequestAgentQuotesDialogOptions, void>({
    containerId: 'react-request-agent-quotes-dialog-root',
    render: ({open, payload, close, showToast}) => islandTree(
        <ReactQueryProvider>
            <RequestAgentQuotesDialog {...payload} open={open} onClose={() => close()} showToast={showToast}/>
        </ReactQueryProvider>
    ),
});

export function openRequestAgentQuotesDialog(options: OpenRequestAgentQuotesDialogOptions, toastService?: ToastService): Promise<void> {
    return host.open(options, toastService);
}

export const reactRequestAgentQuotesDialog = {
    open: openRequestAgentQuotesDialog,
};
