import React from 'react';
import {PageFrame} from '../../components/layout/PageFrame';
import {ErrorBoundary} from '../../components/common/error-boundary';
import {QuotesPage} from './QuotesPage';
import {showPageToast} from '../pageToasts';

export interface QuotesScreenProps {
    /** A quote to open on arrival (a link from the booking app's "Request agent prices"). */
    openJobId?: number;
}

export const QuotesScreen: React.FC<QuotesScreenProps> = ({openJobId}) => (
    <PageFrame section="Dashboards" title="Quotes" scrollable>
        <ErrorBoundary>
            <QuotesPage showToast={showPageToast} initialJobId={openJobId}/>
        </ErrorBoundary>
    </PageFrame>
);
