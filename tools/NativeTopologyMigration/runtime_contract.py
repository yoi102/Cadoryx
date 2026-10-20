"""Preserve every qualified original case while adding explicit affected classes."""
from collections import Counter


def check_cases(current, original, extra_classes):
    current, original = Counter(current), Counter(original)
    assert sum(original.values()) == 708, 'Original 708-case baseline required'
    assert Counter({name: current[name] for name in original}) == original, 'Original case or multiplicity changed'
    additions = current - original
    classes = {'Cadoryx.Tests.' + name + '.' for name in extra_classes}
    assert all(any(name.startswith(prefix) for prefix in classes) for name in additions), 'Unscoped additional case'
    assert all(any(name.startswith(prefix) for name in additions) for prefix in classes), 'Additional class was not exercised'
    return {'original': sum(original.values()), 'additional': sum(additions.values()), 'total': sum(current.values())}
