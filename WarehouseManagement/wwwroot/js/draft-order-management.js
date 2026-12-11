function openDraftModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.add('show');
}

function closeDraftModal(id) {
    const el = document.getElementById(id);
    if (el) el.classList.remove('show');
}

function isDraftRow(row) {
    return Boolean(row && row.dataset.status === 'draft');
}

function openDeleteImportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    document.getElementById('deleteImportId').value = row.dataset.id || '';
    document.getElementById('deleteImportCodeLabel').textContent = row.dataset.code || '';
    openDraftModal('deleteImportDraftModal');
}

function openDeleteExportDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    document.getElementById('deleteExportId').value = row.dataset.id || '';
    document.getElementById('deleteExportCodeLabel').textContent = row.dataset.code || '';
    openDraftModal('deleteExportDraftModal');
}

function openDeleteDamagedDraftModal(btn) {
    const row = btn.closest('tr');
    if (!isDraftRow(row)) return;

    document.getElementById('deleteDamagedId').value = row.dataset.id || '';
    document.getElementById('deleteDamagedCodeLabel').textContent = row.dataset.code || '';
    openDraftModal('deleteDamagedDraftModal');
}

function fillDraftEditForm(form, order) {
    const header = ['id', 'SupplierId', 'ImportDate', 'ExportDate', 'Destination', 'Reason'];
    for (const name of header) {
        const input = form.elements.namedItem(name);
        if (!input) continue;

        const key = name[0].toLowerCase() + name.slice(1);
        if (name === 'SupplierId') {
            input.querySelector('[data-saved-supplier]')?.remove();
            if (!Array.from(input.options).some(option => option.value === String(order.supplierId))) {
                const option = new Option(order.supplierName, order.supplierId);
                option.dataset.savedSupplier = '';
                input.add(option);
            }
        }
        input.value = order[key] ?? '';
    }

    const container = form.querySelector('[data-edit-lines]');
    const template = form.querySelector('[data-edit-line-template]');
    container.replaceChildren();
    order.details.forEach((line, index) => {
        const row = template.content.cloneNode(true);
        const prefix = 'Details[' + index + '].';
        row.querySelector('[data-product-label]').textContent = line.product + ' (' + line.sku + ')';
        for (const input of row.querySelectorAll('[data-field]')) {
            const field = input.dataset.field;
            const key = field[0].toLowerCase() + field.slice(1);
            input.name = prefix + field;
            input.value = line[key] ?? '';
            if (field === 'ExpiryDate') input.required = line.hasExpiry;
        }
        for (const error of row.querySelectorAll('[data-error]')) {
            error.dataset.errorFor = prefix + error.dataset.error;
        }
        container.append(row);
    });
    clearOrderFormErrors(form);
    form.querySelector('[data-form-error]').textContent = '';
}

function openDraftEdit(button, formId, modalId, codeLabelId) {
    const row = button.closest('tr');
    if (!isDraftRow(row)) return null;
    const data = document.getElementById('draftEditData');
    const order = JSON.parse(data.textContent).find(item => String(item.id) === row.dataset.id);
    if (!order) return null;

    const form = document.getElementById(formId);
    fillDraftEditForm(form, order);
    document.getElementById(codeLabelId).textContent = order.code;
    openDraftModal(modalId);
    return form;
}

function openEditImportDraftModal(button) {
    return openDraftEdit(button, 'editImportForm', 'editImportModal', 'editImportCodeLabel');
}

function openEditExportDraftModal(button) {
    return openDraftEdit(button, 'editExportForm', 'editExportModal', 'editExportCodeLabel');
}

function openEditDamagedDraftModal(button) {
    return openDraftEdit(button, 'editDamagedForm', 'editDamagedModal', 'editDamagedCodeLabel');
}

function showDraftEditErrors(form, errors) {
    const fields = new Map(Array.from(form.querySelectorAll('[data-error-for]'), element =>
        [element.dataset.errorFor.toLowerCase(), element]));
    const summary = [];
    for (const [name, messages] of Object.entries(errors)) {
        const error = fields.get(name.toLowerCase());
        if (error) {
            setOrderFieldError(form.elements.namedItem(error.dataset.errorFor), error, messages.join(' '));
        } else {
            summary.push(...messages);
        }
    }
    form.querySelector('[data-form-error]').textContent = summary.join(' ');
}

document.addEventListener('DOMContentLoaded', () => {
    const form = document.querySelector('form[data-draft-edit]');
    if (!form) return;

    form.addEventListener('submit', event => {
        clearOrderFormErrors(form);
        const errors = {};
        for (const input of form.elements) {
            if (input.validity?.valid !== false) continue;
            if (input.name.endsWith('.Quantity')) {
                errors[input.name] = ['Số lượng phải là số nguyên lớn hơn 0.'];
            } else if (input.name.endsWith('.ExpiryDate') && input.validity.valueMissing) {
                errors[input.name] = ['Vui lòng nhập HSD.'];
            } else {
                errors[input.name] = [input.validationMessage];
            }
        }
        if (Object.keys(errors).length > 0) {
            showDraftEditErrors(form, errors);
            event.preventDefault();
        }
    });

    const data = document.getElementById('restoreDraftEdit');
    if (!data) return;

    const state = JSON.parse(data.textContent);
    const row = Array.from(document.querySelectorAll('tr.order-row'))
        .find(item => item.dataset.id === String(state.orderId));
    const editButton = row?.querySelector('button.edit');
    if (!editButton) return;
    editButton.click();

    const fields = new Map(Array.from(form.elements, input => [input.name.toLowerCase(), input]));
    for (const [field, value] of Object.entries(state.values)) {
        const input = fields.get(field.toLowerCase());
        if (!input || input.type === 'hidden' || input.readOnly) continue;
        input.value = value;
        if (value && !input.value && (input.type === 'number' || input.type === 'date')) {
            input.type = 'text';
            input.value = value;
        }
    }
    showDraftEditErrors(form, state.errors);
});
