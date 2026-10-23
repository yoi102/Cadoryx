"""Preserve890 qualified cases, all48 newly affected product cases and8 new cases."""
from collections import Counter

PRODUCT_METHODS={
    'RealCommandUndoRedoSaveReopenAndNativeReplayRetainBothLimits':12,
    'BothLimitRolesInSameOriginalGraphSurviveNativeReplayAndPersistence':6,
    'RotatedSharedLimitsRetainCompleteHoledMaterial':12,
    'NegativeDirectionSharedLimitsRetainCompleteHoledMaterial':6,
    'IncompleteLimitRejectsAtomicallyWithValidationFeedback':12,
}
NEW_METHODS={
    'CompoundFixtureRetainsBothDistinctAndRepeatedOccurrencesAfterInputsDispose',
    'CompoundRawInitializationAndSnapshotReassignmentStayExplicit',
    'LoftDiagnosticFixtureBuildsOriginalSolidAndShellWithoutLosingInputLifetime',
    'LoftNativeSettingsAndReferenceOutputsDoNotPerformAnImplicitBuild',
    'PipeFixtureRetainsSolidAndOriginalFirstLastQueriesRemainIndependent',
    'SewingFixturePreservesAllSixFacesAfterInputsAndSharedOwnerDispose',
    'SewingEmptyOriginalResultsAreNullBeforeAndAfterExplicitPerform',
    'SharedSewingSafeHandleQueryAndReleaseCompleteAll64Rounds',
}


def check_cases(current,original,extra_classes):
    current,original=Counter(current),Counter(original)
    assert sum(original.values())==890,'Exact independently qualified890 baseline required'
    assert not original-current,'Original case name or multiplicity lost'
    assert extra_classes==['FiniteSurfaceFromProductTests','NativeConstructionSemanticsTests']
    additions=current-original;product=Counter();new=Counter()
    for name,count in additions.items():
        assert count==1,'Additional cases must retain unique original theory display names'
        if name.startswith('Cadoryx.Tests.FiniteSurfaceFromProductTests.'):
            method=name.split('FiniteSurfaceFromProductTests.',1)[1].split('(',1)[0];product[method]+=count
        else:
            assert name.startswith('Cadoryx.Tests.NativeConstructionSemanticsTests.');new[name]+=count
    assert product==Counter(PRODUCT_METHODS)
    assert new==Counter({'Cadoryx.Tests.NativeConstructionSemanticsTests.'+name:1 for name in NEW_METHODS})
    return {'original':890,'additionalExisting':48,'additional':8,'total':sum(current.values())}
